namespace ServiceLib.Tests.Services;

public class NodeCheckHistoryTests
{
    [Test]
    public async Task DuplicateProfiles_ShouldRecordOneAttemptPerRunAndUpgradeHistoryOnlyOnce()
    {
        var path = Path.Combine(Path.GetTempPath(), $"v2rayn-history-{Guid.NewGuid():N}.db");
        try
        {
            var profiles = Enumerable.Range(1, 3).Select(index => CreateProfile($"row-{index}")).ToArray();
            var results = profiles.Select((profile, index) => (profile, (int?)(25 + index))).ToArray();
            var key = NodeCheckHistoryManager.GetKey(profiles[0]);
            using (var db = new SQLiteConnection(path, false))
            {
                db.CreateTable<NodeCheckHistory>();
                db.Insert(new NodeCheckHistory { Key = key, Attempts = 12, Successes = 12 });
                db.Insert(new NodeCheckHistory { Key = "old-fingerprint", Attempts = 36, Successes = 36 });

                var summaries = RecordRun(db, results);
                await summaries.Count.Should().BeEqualTo(1);
                var history = db.Table<NodeCheckHistory>().Single();
                await history.Attempts.Should().BeEqualTo(1L);
                await history.Successes.Should().BeEqualTo(1L);
            }

            using (var db = new SQLiteConnection(path, false))
            {
                // Simulate startup using a new connection to the same database.
                db.RunInTransaction(() => NodeCheckHistoryManager.EnsureFormat(db));
                await db.Table<NodeCheckHistory>().Single().Attempts.Should().BeEqualTo(1L);
                RecordRun(db, results);
                var summaries = RecordRun(db, results);
                var history = db.Table<NodeCheckHistory>().Single();
                await history.Attempts.Should().BeEqualTo(3L);
                await history.Successes.Should().BeEqualTo(3L);
                foreach (var profile in profiles)
                {
                    var row = new ProfileItemModel();
                    row.SetNodeChecks(summaries[NodeCheckHistoryManager.GetKey(profile)]);
                    await row.NodeCheckDisplay.Should().BeEqualTo("100%|3");
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task MeasuredFailure_ShouldWinAndMissingResultsShouldNotCount()
    {
        using var db = new SQLiteConnection(":memory:", false);
        db.CreateTable<NodeCheckHistory>();
        var skipped = CreateProfile("skipped");
        skipped.Port++;

        var summaries = RecordRun(db,
        [
            (CreateProfile("failed"), -1),
            (CreateProfile("success"), 25),
            (CreateProfile("cancelled"), null),
            (skipped, null),
        ]);
        var history = db.Table<NodeCheckHistory>().Single();
        await summaries.Count.Should().BeEqualTo(1);
        await history.Attempts.Should().BeEqualTo(1L);
        await history.Successes.Should().BeEqualTo(0L);
        await JsonUtils.Deserialize<int[]>(history.RecentDelays)!.Single().Should().BeEqualTo(-1);
    }

    [Test]
    public async Task RecentWindow_ShouldChangeRecentRateWithoutChangingLifetimeRate()
    {
        using var db = CreateDedupDatabase();
        var profile = CreateProfile("window");
        RecordRun(db, [(profile, 25)]);
        RecordRun(db, [(profile, -1)]);
        var recentOne = NodeCheckHistoryManager.RecordRun(db, [(profile, 26)], 1).Values.Single();
        var recentTwo = NodeCheckHistoryManager.RecordRun(db, [(profile, -1)], 2).Values.Single();

        await recentOne.RecentRate.Should().BeEqualTo(1d);
        await recentOne.Rate.Should().BeEqualTo(2d / 3);
        await recentTwo.RecentRate.Should().BeEqualTo(0.5d);
        await recentTwo.RecentCount.Should().BeEqualTo(2);
    }

    [Test]
    public async Task ConnectionParameters_ShouldDistinguishFingerprints()
    {
        var profile = CreateProfile("base");
        var alpn = CreateProfile("alpn");
        alpn.Alpn = "h2";
        var fingerprint = CreateProfile("fingerprint");
        fingerprint.Fingerprint = "chrome";
        var protocol = CreateProfile("protocol");
        protocol.SetProtocolExtra(new() { Flow = "xtls-rprx-vision" });

        var keys = new[] { profile, alpn, fingerprint, protocol }.Select(NodeCheckHistoryManager.GetKey);
        await keys.Distinct().Count().Should().BeEqualTo(4);
    }

    [Test]
    public async Task Deduplication_ShouldKeepActiveProfileAndSharedHistoryWithinEachSubscription()
    {
        using var db = CreateDedupDatabase();
        var old = CreateProfile("old");
        var active = CreateProfile("active");
        active.Remarks = "Active copy";
        active.Address = old.Address.ToUpperInvariant();
        var other = CreateProfile("other-sub");
        other.Subid = "other";
        db.InsertAll(new[] { old, active, other });
        RecordRun(db, [(old, 25), (active, 27)]);

        (int Total, int Remaining) result = default;
        db.RunInTransaction(() => result = ConfigHandler.DedupServerList(db, "", active.IndexId, true));

        await result.Should().BeEqualTo((3, 2));
        await db.Table<ProfileItem>().Count().Should().BeEqualTo(2);
        await db.Find<ProfileItem>(active.IndexId).Should().NotBeNull();
        await db.Find<ProfileItem>(other.IndexId).Should().NotBeNull();
        var history = db.Table<NodeCheckHistory>().Single();
        await history.Key.Should().BeEqualTo(NodeCheckHistoryManager.GetKey(active));
        await history.Attempts.Should().BeEqualTo(1L);
    }

    [Test]
    public async Task Deduplication_ShouldKeepReferencedProfilesAndProfilesWithDifferentConnectionSettings()
    {
        using var db = CreateDedupDatabase();
        var referenced = CreateProfile("referenced");
        var spare = CreateProfile("spare");
        var chain = new ProfileItem { IndexId = "chain", ConfigType = EConfigType.ProxyChain };
        chain.SetProtocolExtra(new() { ChildItems = referenced.IndexId });
        var tls = CreateProfile("tls");
        tls.Subid = "tls-sub";
        var insecure = CreateProfile("insecure");
        insecure.Subid = tls.Subid;
        insecure.AllowInsecure = Global.StringTrue;
        await NodeCheckHistoryManager.GetKey(tls).Should().BeEqualTo(NodeCheckHistoryManager.GetKey(insecure));
        db.InsertAll(new[] { referenced, spare, chain, tls, insecure });

        db.RunInTransaction(() => ConfigHandler.DedupServerList(db, "", "", false));

        await db.Find<ProfileItem>(spare.IndexId).Should().BeNull();
        await db.Table<ProfileItem>().Count().Should().BeEqualTo(4);
    }

    [Test]
    public async Task GroupLoad_OnlySummarizesVisibleProfilesButRetainsOtherGroups()
    {
        using var db = CreateDedupDatabase();
        var visible = CreateProfile("visible");
        var duplicate = CreateProfile("duplicate");
        var hidden = CreateProfile("hidden");
        hidden.Subid = "other";
        hidden.Port++;
        var retired = CreateProfile("retired");
        retired.Port += 2;
        db.InsertAll(new[] { visible, duplicate, hidden });
        RecordRun(db, [(visible, 25), (hidden, 30), (retired, 40)]);
        var settings = new SpeedTestItem { NodeCheckRetentionDays = 1 };
        var start = DateTimeOffset.UtcNow;
        var hiddenKey = NodeCheckHistoryManager.GetKey(hidden);
        // A corrupt timestamp in another group must not prevent this group's summaries from loading.
        db.Execute("UPDATE NodeCheckHistory SET LastSuccess = ? WHERE Key = ?", long.MaxValue, hiddenKey);

        var group = NodeCheckHistoryManager.Load(db, settings, start, [visible.IndexId, duplicate.IndexId]);
        await group.Count.Should().BeEqualTo(2);
        await group[visible.IndexId].Summary!.Attempts.Should().BeEqualTo(1L);
        await group[duplicate.IndexId].Summary!.Attempts.Should().BeEqualTo(1L);
        await db.Find<NodeCheckHistory>(hiddenKey).MissingSince.Should().BeEqualTo(0L);

        var ids = Enumerable.Range(1, Global.SqliteMaxBatchSize).Select(i => $"removed-{i}").Append(visible.IndexId);
        var paged = NodeCheckHistoryManager.Load(db, settings, start.AddMinutes(1), ids, cleanup: false);
        await paged.Single().Value.Summary!.Attempts.Should().BeEqualTo(1L);

        var empty = NodeCheckHistoryManager.Load(db, settings, start.AddDays(1), []);
        await empty.Count.Should().BeEqualTo(0);
        await db.Find<NodeCheckHistory>(NodeCheckHistoryManager.GetKey(retired)).Should().BeNull();
        await db.Find<NodeCheckHistory>(hiddenKey).Attempts.Should().BeEqualTo(1L);
    }

    [Test]
    public async Task ReturnBetweenCleanups_RestartsRetentionForViewedAndMeasuredProfiles()
    {
        using var db = CreateDedupDatabase();
        var viewed = CreateProfile("viewed");
        var measured = CreateProfile("measured");
        measured.Port++;
        RecordRun(db, [(viewed, 25), (measured, 30)]);
        var settings = new SpeedTestItem { NodeCheckRetentionDays = 1 };
        var start = DateTimeOffset.UtcNow;
        NodeCheckHistoryManager.Load(db, settings, start);
        db.InsertAll(new[] { viewed, measured });
        RecordRun(db, [(measured, 35)]);
        await db.Find<NodeCheckHistory>(NodeCheckHistoryManager.GetKey(measured)).MissingSince.Should().BeEqualTo(0L);
        var group = NodeCheckHistoryManager.Load(db, settings, start.AddMinutes(1), [viewed.IndexId], cleanup: false);
        await group.Count.Should().BeEqualTo(1);
        await group[viewed.IndexId].Summary!.Attempts.Should().BeEqualTo(1L);
        db.DeleteAll<ProfileItem>();
        NodeCheckHistoryManager.Load(db, settings, start.AddDays(1));
        await db.Table<NodeCheckHistory>().Count().Should().BeEqualTo(2);
        await db.Find<NodeCheckHistory>(NodeCheckHistoryManager.GetKey(viewed)).MissingSince
            .Should().BeEqualTo(start.AddDays(1).ToUnixTimeSeconds());
    }

    [Test]
    public async Task Retention_ShouldOnlyDeleteAbsentProfilesAfterTheCutoff()
    {
        using var db = CreateDedupDatabase();
        var restored = CreateProfile("restored");
        var retired = CreateProfile("retired");
        var recentlyRemoved = CreateProfile("recent");
        retired.Port++;
        recentlyRemoved.Port += 2;
        RecordRun(db, [(restored, 20), (retired, 30), (recentlyRemoved, 40)]);

        var start = DateTimeOffset.Parse("2026-12-01T00:00:00Z");
        var settings = new SpeedTestItem { NodeCheckRetentionDays = 7 };
        NodeCheckHistoryManager.Load(db, settings, start);
        db.Insert(recentlyRemoved);
        NodeCheckHistoryManager.Load(db, settings, start.AddDays(1));
        db.Delete(recentlyRemoved);
        NodeCheckHistoryManager.Load(db, settings, start.AddDays(2));
        db.Insert(restored);

        var summaries = NodeCheckHistoryManager.Load(db, settings, start.AddDays(7));
        await summaries[restored.IndexId].Summary!.Attempts.Should().BeEqualTo(1L);
        await db.Find<NodeCheckHistory>(NodeCheckHistoryManager.GetKey(restored)).MissingSince.Should().BeEqualTo(0L);
        await db.Find<NodeCheckHistory>(NodeCheckHistoryManager.GetKey(retired)).Should().BeNull();
        await db.Find<NodeCheckHistory>(NodeCheckHistoryManager.GetKey(recentlyRemoved)).MissingSince
            .Should().BeEqualTo(start.AddDays(2).ToUnixTimeSeconds());
    }

    private static SQLiteConnection CreateDedupDatabase()
    {
        var db = new SQLiteConnection(":memory:", false);
        db.CreateTable<ProfileItem>();
        db.CreateTable<SubItem>();
        db.CreateTable<NodeCheckHistory>();
        return db;
    }

    private static Dictionary<string, NodeCheckSummary> RecordRun(
        SQLiteConnection db, IEnumerable<(ProfileItem Profile, int? Delay)> results)
    {
        Dictionary<string, NodeCheckSummary> summaries = [];
        db.RunInTransaction(() => summaries = NodeCheckHistoryManager.RecordRun(db, results, 20));
        return summaries;
    }

    private static ProfileItem CreateProfile(string indexId) => new()
    {
        IndexId = indexId,
        ConfigType = EConfigType.VLESS,
        Address = "example.invalid",
        Port = 443,
        Password = "2a03399f-9911-416e-9fd8-167facf091a3",
        StreamSecurity = "tls",
        Sni = "example.invalid",
    };
}
