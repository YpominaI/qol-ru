using System.Security.Cryptography;
using System.Text;

namespace ServiceLib.Manager;

public static class NodeCheckHistoryManager
{
    public const int MaxRecentChecks = 1000;
    private const int FormatVersion = 1;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset _lastCleanup;

    public static string GetKey(ProfileItem profile)
    {
        var identity = profile.IsComplex() || profile.ConfigType == EConfigType.Outbound
            ? JsonUtils.Serialize(new { profile.ConfigType, profile.IndexId })
            : JsonUtils.Serialize(new
            {
                profile.ConfigType,
                Address = IPAddress.TryParse(profile.Address, out var address)
                    ? address.ToString()
                    : profile.Address?.Trim().ToLowerInvariant(),
                profile.Port,
                Network = profile.GetNetwork(),
                Transport = profile.GetTransportExtra(),
                Sni = profile.Sni?.Trim().ToLowerInvariant() ?? string.Empty,
                profile.StreamSecurity,
                profile.Alpn,
                profile.Fingerprint,
                Protocol = profile.GetProtocolExtra(),
                profile.PublicKey,
                profile.ShortId,
                profile.Username,
                Password = Guid.TryParse(profile.Password, out var uuid) ? uuid.ToString() : profile.Password,
            });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    internal static async Task<Dictionary<string, NodeCheckSummary>> RecordRunAsync(
        IEnumerable<(ProfileItem Profile, int? Delay)> results, int recentCount)
    {
        await Gate.WaitAsync();
        try
        {
            Dictionary<string, NodeCheckSummary> summaries = [];
            await SQLiteHelper.Instance.RunInTransactionAsync(db => summaries = RecordRun(db, results, recentCount));
            return summaries;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NodeCheckHistoryManager), ex);
            NoticeManager.Instance.SendMessageAndEnqueue(ResUI.NodeCheckHistorySaveFailed);
            return [];
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static Dictionary<string, NodeCheckSummary> RecordRun(
        SQLiteConnection db, IEnumerable<(ProfileItem Profile, int? Delay)> results, int recentCount)
    {
        EnsureFormat(db);
        var summaries = new Dictionary<string, NodeCheckSummary>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var group in results.Where(result => result.Delay.HasValue).GroupBy(result => GetKey(result.Profile)))
        {
            // A measured failure takes precedence over all successful delays.
            var delay = group.Min(result => result.Delay!.Value);
            var history = db.Find<NodeCheckHistory>(group.Key) ?? new NodeCheckHistory { Key = group.Key };
            history.MissingSince = 0;
            history.Attempts++;
            if (delay >= 0)
            {
                history.Successes++;
                history.LastSuccess = now;
            }

            var delays = JsonUtils.Deserialize<List<int>>(history.RecentDelays) ?? [];
            delays.Add(delay);
            history.RecentDelays = JsonUtils.Serialize(delays.TakeLast(MaxRecentChecks));
            db.InsertOrReplace(history);
            summaries.Add(group.Key, Summarize(history, recentCount));
        }
        return summaries;
    }

    internal static void EnsureFormat(SQLiteConnection db)
    {
        db.Execute("CREATE TABLE IF NOT EXISTS NodeCheckHistoryFormat (Id INTEGER PRIMARY KEY, Version INTEGER NOT NULL)");
        if (db.ExecuteScalar<int>("SELECT Version FROM NodeCheckHistoryFormat WHERE Id = 1") >= FormatVersion)
        {
            return;
        }

        db.DeleteAll<NodeCheckHistory>();
        db.Execute("INSERT OR REPLACE INTO NodeCheckHistoryFormat (Id, Version) VALUES (1, ?)", FormatVersion);
    }

    public static async Task<Dictionary<string, (string Key, NodeCheckSummary? Summary)>> LoadAsync(
        SpeedTestItem settings, IEnumerable<string>? visibleIds = null)
    {
        await Gate.WaitAsync();
        try
        {
            Dictionary<string, (string Key, NodeCheckSummary? Summary)> summaries = [];
            var now = DateTimeOffset.UtcNow;
            var cleanup = now < _lastCleanup || now - _lastCleanup >= TimeSpan.FromHours(1);
            await SQLiteHelper.Instance.RunInTransactionAsync(db =>
                summaries = Load(db, settings, now, visibleIds, cleanup));
            if (cleanup)
            {
                _lastCleanup = now;
            }
            return summaries;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(NodeCheckHistoryManager), ex);
            return [];
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static Dictionary<string, (string Key, NodeCheckSummary? Summary)> Load(
        SQLiteConnection db, SpeedTestItem settings, DateTimeOffset now,
        IEnumerable<string>? visibleIds = null, bool cleanup = true)
    {
        EnsureFormat(db);
        var visible = visibleIds?.ToHashSet();
        var keys = new Dictionary<string, string>();
        if (cleanup || visible == null)
        {
            // Only a global snapshot can establish that a node is absent from every group.
            var present = new HashSet<string>();
            foreach (var profile in db.Table<ProfileItem>().Deferred())
            {
                var key = GetKey(profile);
                present.Add(key);
                if (visible == null || visible.Contains(profile.IndexId))
                {
                    keys[profile.IndexId] = key;
                }
            }
            if (cleanup)
            {
                ApplyRetention(db, present, settings.NodeCheckRetentionDays, now);
            }
        }
        else
        {
            foreach (var batch in visible.Chunk(Global.SqliteMaxBatchSize))
            {
                // sqlite-net translates Enumerable.Contains, not the array-to-span conversion.
                foreach (var profile in db.Table<ProfileItem>().Where(profile => Enumerable.Contains(batch, profile.IndexId)))
                {
                    keys[profile.IndexId] = GetKey(profile);
                }
            }
        }

        var summaries = new Dictionary<string, NodeCheckSummary>();
        foreach (var batch in keys.Values.Distinct().Chunk(Global.SqliteMaxBatchSize))
        {
            foreach (var row in db.Table<NodeCheckHistory>().Where(row => Enumerable.Contains(batch, row.Key)))
            {
                // A node may return and disappear again between global cleanups.
                if (row.MissingSince != 0)
                {
                    db.Execute("UPDATE NodeCheckHistory SET MissingSince = 0 WHERE Key = ?", row.Key);
                }
                summaries[row.Key] = Summarize(row, settings.NodeCheckRecentCount);
            }
        }
        return keys.ToDictionary(pair => pair.Key,
            pair => (pair.Value, summaries.GetValueOrDefault(pair.Value)));
    }

    private static void ApplyRetention(SQLiteConnection db, HashSet<string> present, int retentionDays, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-Math.Clamp(retentionDays, 1, 3650)).ToUnixTimeSeconds();
        foreach (var row in db.Query<NodeCheckHistory>("SELECT Key, MissingSince FROM NodeCheckHistory"))
        {
            if (present.Contains(row.Key))
            {
                if (row.MissingSince != 0)
                {
                    db.Execute("UPDATE NodeCheckHistory SET MissingSince = 0 WHERE Key = ?", row.Key);
                }
            }
            else if (row.MissingSince == 0)
            {
                db.Execute("UPDATE NodeCheckHistory SET MissingSince = ? WHERE Key = ?", now.ToUnixTimeSeconds(), row.Key);
            }
            else if (row.MissingSince <= cutoff)
            {
                db.Delete(row);
            }
        }
    }

    private static NodeCheckSummary Summarize(NodeCheckHistory history, int recentCount)
    {
        var delays = (JsonUtils.Deserialize<List<int>>(history.RecentDelays) ?? [])
            .TakeLast(Math.Clamp(recentCount, 1, MaxRecentChecks)).ToArray();
        var successful = delays.Where(delay => delay >= 0).Order().ToArray();
        double? median = successful.Length == 0 ? null
            : (successful[(successful.Length - 1) / 2] + (double)successful[successful.Length / 2]) / 2;
        return new(history.Attempts, (double)history.Successes / history.Attempts, delays.Length,
            delays.Length == 0 ? 0 : (double)successful.Length / delays.Length, median,
            history.LastSuccess == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(history.LastSuccess));
    }
}
