using System.Text;
using System.Text.Json.Nodes;
using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Services;

public class RussianRoutingPresetsTests
{
    [Test]
    public async Task Install_ShouldProvideAllRussianChoicesOfflineAndKeepExistingSelection()
    {
        using var db = new SQLiteConnection(":memory:");
        db.CreateTable<RoutingItem>();
        db.Insert(new RoutingItem { Id = "my-rules", IsActive = true, Remarks = "My rules", RuleSet = "[]" });

        db.RunInTransaction(() => RussianRoutingPresets.Install(db, null, false));
        db.RunInTransaction(() => RussianRoutingPresets.Install(db, null, false));

        var choices = db.Table<RoutingItem>().ToList();
        await choices.Count.Should().BeEqualTo(7);
        await choices.Single(item => item.IsActive).Id.Should().BeEqualTo("my-rules");
        await choices.Count(RussianRulesCache.IsRussianPreset).Should().BeEqualTo(5);
        await choices.Any(item => item.RuleSet.Contains("geosite:cn")).Should().BeFalse();
    }

    [Test]
    public async Task Install_ShouldAddOnlyZapretPresetsToVersionOneAndKeepExistingEdits()
    {
        using var db = new SQLiteConnection(":memory:");
        db.CreateTable<RoutingItem>();
        db.Execute("CREATE TABLE QolRoutingDefaults (Version INTEGER PRIMARY KEY)");
        db.Execute("INSERT INTO QolRoutingDefaults (Version) VALUES (1)");
        db.Insert(new RoutingItem { Id = "qol-ruv1-blocked", Remarks = "Edited", IsActive = true, RuleSet = "[]" });

        db.RunInTransaction(() => RussianRoutingPresets.Install(db, null, false));
        db.RunInTransaction(() => RussianRoutingPresets.Install(db, null, false));

        var choices = db.Table<RoutingItem>().ToList();
        await choices.Select(item => item.Id).Should().BeEquivalentTo(
            ["qol-ruv1-blocked", RussianRoutingPresets.ZapretExceptRuId, RussianRoutingPresets.ZapretBlockedId]);
        var edited = choices.Single(item => item.IsActive);
        await edited.Id.Should().BeEqualTo("qol-ruv1-blocked");
        await edited.Remarks.Should().BeEqualTo("Edited");
        await edited.RuleSet.Should().BeEqualTo("[]");
    }

    [Test]
    [Arguments(ECoreType.Xray)]
    [Arguments(ECoreType.sing_box)]
    public async Task Zapret_ShouldKeepDirectDomainsAndTunProcessBeforeBlockedRoutes(ECoreType core)
    {
        using var db = new SQLiteConnection(":memory:");
        db.CreateTable<RoutingItem>();
        RussianRoutingPresets.Install(db, null, false);
        var preset = db.Find<RoutingItem>(RussianRoutingPresets.ZapretBlockedId);
        var config = CoreConfigTestFactory.CreateConfigWithTun(core, enableIPv6Address: false);
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        var context = CoreConfigTestFactory.CreateContext(config, node, core) with { RoutingItem = preset };
        var result = await CoreConfigHandler.GenerateClientConfig(context, null);
        await result.Success.Should().BeTrue();
        var json = JsonUtils.ParseJson(result.Data!.ToString())!;
        var xray = core == ECoreType.Xray;
        var rules = json[xray ? "routing" : "route"]!["rules"]!.AsArray().OfType<JsonObject>().ToList();
        var outbound = xray ? "outboundTag" : "outbound";
        var outDirect = rules.Where(rule => rule[outbound]?.GetValue<string>() == Global.DirectTag).ToList();
        var domain = outDirect.Single(rule => rule.ToJsonString().Contains("googlevideo.com"));
        var discord = outDirect.Single(rule => rule.ToJsonString().Contains("discord.media"));
        var process = outDirect.Single(rule => rule.ToJsonString().Contains("Discord.exe", StringComparison.OrdinalIgnoreCase));
        var genericUdp = rules.Single(rule => rule[outbound]?.GetValue<string>() == Global.ProxyTag
            && (rule.ToJsonString().Contains("50000") && rule.ToJsonString().Contains("65535")));
        await (rules.IndexOf(domain) < rules.IndexOf(genericUdp) && rules.IndexOf(discord) < rules.IndexOf(genericUdp)
            && rules.IndexOf(process) < rules.IndexOf(genericUdp)).Should().BeTrue();
        await process.ToJsonString().Contains("\"tun\"").Should().BeTrue();
        await process.ToJsonString().Contains("\"udp\"").Should().BeTrue();
        await domain.ToJsonString().Contains("\"googleapis.com\"").Should().BeFalse();
    }

    [Test]
    public async Task Install_ShouldReplaceUnchangedInactiveStockPresetsButKeepEditedRules()
    {
        using var db = new SQLiteConnection(":memory:");
        db.CreateTable<RoutingItem>();
        db.Insert(new RoutingItem
        {
            Id = "stock", Remarks = "V4-绕过大陆(Whitelist)",
            RuleSet = EmbedUtils.GetEmbedText(Global.CustomRoutingFileName + "white"),
        });
        db.Insert(new RoutingItem { Id = "edited", Remarks = "V4-黑名单(Blacklist)", RuleSet = "[]" });

        db.RunInTransaction(() => RussianRoutingPresets.Install(db, null, false));

        await (db.Find<RoutingItem>("stock") == null).Should().BeTrue();
        var edited = db.Find<RoutingItem>("edited");
        await edited.RuleSet.Should().BeEqualTo("[]");
        await edited.Remarks.Should().BeEqualTo("Прежний список блокировок");
    }

    [Test]
    [Arguments(ECoreType.Xray)]
    [Arguments(ECoreType.sing_box)]
    public async Task Resolve_ShouldUseStandardRoutingWhenTheRussianDataIsUnavailable(ECoreType coreType)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        config.ConstItem.EnableRussianRulesCache = false;
        var original = new RoutingItem
        {
            Id = "selected",
            Remarks = "RUv1-Test",
            RuleSet = """[{"ip":["geoip:qol-unavailable-test"],"outboundTag":"proxy"}]""",
        };
        var context = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(coreType), coreType) with
        {
            RoutingItem = original,
        };
        string? warning = null;
        var (main, pre) = await CoreManager.ResolveRussianRoutingAsync(context, context, false, message =>
        {
            warning = message;
            return Task.CompletedTask;
        });

        await main.RoutingItem!.Id.Should().BeEqualTo("qol-standard");
        await pre!.RoutingItem!.Id.Should().BeEqualTo("qol-standard");
        await context.RoutingItem!.Id.Should().BeEqualTo("selected");
        await (warning?.Contains("RUv1-Test") ?? false).Should().BeTrue();
        await RussianRulesCache.GetPresetTags(main.RoutingItem).Length.Should().BeEqualTo(0);
        var generated = await CoreConfigHandler.GenerateClientConfig(main, null);
        await generated.Success.Should().BeTrue();
        await generated.Data!.ToString()!.Contains("qol-unavailable-test").Should().BeFalse();
    }

    [Test]
    public async Task BlockedPreset_ShouldRouteInternalDnsBeforeUserRulesWithoutChangingPublicDnsIpRule()
    {
        using var db = new SQLiteConnection(":memory:");
        db.CreateTable<RoutingItem>();
        RussianRoutingPresets.Install(db, null, false);
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        var context = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray), ECoreType.Xray) with
        {
            RoutingItem = db.Find<RoutingItem>("qol-ruv1-blocked"),
        };
        var result = await CoreConfigHandler.GenerateClientConfig(context, null);
        await result.Success.Should().BeTrue();
        var rules = JsonUtils.ParseJson(result.Data!.ToString())!["routing"]!["rules"]!.AsArray().OfType<JsonObject>().ToList();
        var directDns = rules.Single(rule => rule["inboundTag"]?.AsArray()
            .Any(tag => tag!.GetValue<string>().StartsWith(Global.DirectDnsTag, StringComparison.Ordinal)) == true);
        var proxyDns = rules.Single(rule => rule["inboundTag"]?.AsArray()
            .Any(tag => tag!.GetValue<string>() == Global.DnsTag) == true);
        var publicDns = rules.Single(rule => rule["ip"]?.AsArray()
            .Any(ip => ip!.GetValue<string>() == "1.1.1.1") == true);
        var catchAll = rules.Single(rule => rule["port"]?.GetValue<string>() == "0-65535");

        await directDns["outboundTag"]!.GetValue<string>().Should().BeEqualTo(Global.DirectTag);
        await proxyDns["outboundTag"]!.GetValue<string>().Should().BeEqualTo(Global.ProxyTag);
        await publicDns["outboundTag"]!.GetValue<string>().Should().BeEqualTo(Global.ProxyTag);
        await catchAll["outboundTag"]!.GetValue<string>().Should().BeEqualTo(Global.DirectTag);
        await (rules.IndexOf(directDns) < rules.IndexOf(proxyDns)
            && rules.IndexOf(proxyDns) < rules.IndexOf(publicDns)
            && rules.IndexOf(publicDns) < rules.IndexOf(catchAll)).Should().BeTrue();
    }

    [Test]
    public async Task Resolve_ShouldUseTheSameRussianGeositeFileForRoutingAndDns()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.ConstItem.EnableRussianRulesCache = false;
        var context = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray), ECoreType.Xray) with
        {
            RoutingItem = new RoutingItem
            {
                Remarks = "RUv1-Test",
                RuleSet = """
                    [{"domain":["geosite:ru-blocked"],"outboundTag":"proxy"},
                     {"domain":["geosite:ru-available-only-inside"],"outboundTag":"direct"}]
                    """,
            },
        };
        var path = Path.Combine(AppContext.BaseDirectory, "bin", "ruv1-bundled-geosite.dat");
        var cachedPath = Path.Combine(AppContext.BaseDirectory, "bin", "ruv1-geosite.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = File.Open(path, FileMode.CreateNew))
        using (var writer = new BinaryWriter(stream))
        {
            foreach (var tag in new[] { "ru-blocked", "ru-available-only-inside" })
            {
                var name = Encoding.ASCII.GetBytes(tag);
                writer.Write((byte)0x0a);
                writer.Write7BitEncodedInt(name.Length + 4);
                writer.Write((byte)0x0a);
                writer.Write7BitEncodedInt(name.Length);
                writer.Write(name);
                writer.Write(new byte[] { 0x12, 0 });
            }
        }

        try
        {
            var (main, _) = await CoreManager.ResolveRussianRoutingAsync(context, null, false,
                warning => throw new InvalidOperationException(warning));
            var result = await CoreConfigHandler.GenerateClientConfig(main, null);
            await result.Success.Should().BeTrue();
            var json = JsonUtils.ParseJson(result.Data!.ToString())!;
            var dnsDomains = json["dns"]!["servers"]!.AsArray().OfType<JsonObject>()
                .SelectMany(server => server["domains"]?.AsArray().Select(domain => domain!.GetValue<string>()) ?? [])
                .Where(domain => domain.StartsWith("geosite:") || domain.StartsWith("ext:"))
                .Distinct()
                .ToArray();
            var routingDomains = json["routing"]!["rules"]!.AsArray()
                .SelectMany(rule => rule!["domain"]?.AsArray().Select(domain => domain!.GetValue<string>()) ?? [])
                .ToArray();

            var expected = new[] { "ext:ruv1-bundled-geosite.dat:ru-blocked", "ext:ruv1-bundled-geosite.dat:ru-available-only-inside" };
            await dnsDomains.Should().BeEquivalentTo(expected);
            await routingDomains.Should().BeEquivalentTo(expected);

            File.Copy(path, cachedPath);
            await RussianGeoData.GetLocalPath("geosite", ["ru-blocked", "ru-available-only-inside"])
                .Should().BeEqualTo(cachedPath);
        }
        finally
        {
            File.Delete(path);
            File.Delete(cachedPath);
        }
    }

    [Test]
    public async Task GeoData_ShouldRequireEveryTagAndRejectTruncatedFiles()
    {
        var path = Path.GetTempFileName();
        try
        {
            var entry = new byte[] { 0x0a, 6, 0x0a, 2, (byte)'R', (byte)'U', 0x12, 0 }; // RU, followed by an empty data entry.
            File.WriteAllBytes(path, entry);
            await RussianGeoData.ContainsTags(path, ["ru"]).Should().BeTrue();
            await RussianGeoData.ContainsTags(path, ["ru", "ru-blocked"]).Should().BeFalse();
            File.WriteAllBytes(path, entry[..^1]);
            await RussianGeoData.ContainsTags(path, ["ru"]).Should().BeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
