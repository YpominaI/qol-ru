namespace ServiceLib.Services;

internal static class RussianRoutingPresets
{
    private const int DefaultsVersion = 2;
    internal const string ZapretExceptRuId = "qol-ruv1-except-ru-zapret";
    internal const string ZapretBlockedId = "qol-ruv1-blocked-zapret";

    internal static void Install(SQLiteConnection db, string? legacyActiveId, bool restoreMissing)
    {
        db.Execute("CREATE TABLE IF NOT EXISTS QolRoutingDefaults (Version INTEGER PRIMARY KEY)");
        var version = db.ExecuteScalar<int>("SELECT COALESCE(MAX(Version), 0) FROM QolRoutingDefaults");
        var existing = db.Table<RoutingItem>().ToList();
        if (!restoreMissing && version >= DefaultsVersion && existing.Count != 0)
        {
            return;
        }

        if (version == 0 || restoreMissing)
        {
            MigrateLegacyPresets(db, existing, legacyActiveId);
            existing = db.Table<RoutingItem>().ToList();
        }

        if (!existing.Any(item => item.IsActive) && existing.FirstOrDefault(item => item.Id == legacyActiveId) is { } active)
        {
            active.IsActive = true;
            db.Update(active);
        }

        var sort = existing.Select(item => item.Sort).DefaultIfEmpty().Max();
        var presets = !restoreMissing && version == 1 && existing.Count > 0
            ? CreatePresets().Where(item => item.Id is ZapretExceptRuId or ZapretBlockedId)
            : CreatePresets();
        foreach (var preset in presets)
        {
            if (existing.Any(item => item.Id == preset.Id || item.Remarks == preset.Remarks))
            {
                continue;
            }
            preset.Sort = ++sort;
            preset.IsActive = existing.Count == 0;
            db.Insert(preset);
            existing.Add(preset);
        }
        db.Execute("INSERT OR IGNORE INTO QolRoutingDefaults (Version) VALUES (?)", DefaultsVersion);
    }

    private static void MigrateLegacyPresets(SQLiteConnection db, List<RoutingItem> existing, string? legacyActiveId)
    {
        foreach (var item in existing)
        {
            var (resource, name) = item.Remarks switch
            {
                "V4-绕过大陆(Whitelist)" => ("white", "Прежний список исключений"),
                "V4-黑名单(Blacklist)" => ("black", "Прежний список блокировок"),
                "V4-全局(Global)" => ("global", "Прежняя общая маршрутизация"),
                _ => ("", ""),
            };
            if (resource.Length == 0)
            {
                continue;
            }

            var original = EmbedUtils.GetEmbedText(Global.CustomRoutingFileName + resource);
            if (!item.IsActive && item.Id != legacyActiveId && item.Url.IsNullOrEmpty()
                && item.CustomIcon.IsNullOrEmpty() && item.CustomRulesetPath4Singbox.IsNullOrEmpty()
                && item.DomainStrategy.IsNullOrEmpty() && item.DomainStrategy4Singbox.IsNullOrEmpty()
                && CompareRules(item.RuleSet, original))
            {
                db.Delete(item);
            }
            else
            {
                item.Remarks = name;
                db.Update(item);
            }
        }
    }

    internal static RoutingItem Fallback() => Create("qol-standard", "Штатная маршрутизация", false,
        [new() { Ip = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7", "fe80::/10"], OutboundTag = Global.DirectTag },
         FinalRule(Global.ProxyTag)]);

    private static RoutingItem[] CreatePresets()
    {
        // Same route choices as the public Runetfreedom RUv1 catalog; the Geo data is fetched independently.
        RulesItem[] common =
        [
            new() { Domain = ["geosite:category-ads-all"], OutboundTag = Global.BlockTag, Remarks = "Блокировка рекламы" },
            new() { Ip = ["geoip:private"], OutboundTag = Global.DirectTag, Remarks = "Локальные сети напрямую" },
            new() { Domain = ["geosite:private"], OutboundTag = Global.DirectTag, Remarks = "Локальные домены напрямую" },
        ];
        var torrent = new RulesItem { Protocol = ["bittorrent"], OutboundTag = Global.DirectTag, Remarks = "Торренты напрямую" };
        var russia = new RulesItem { Ip = ["geoip:ru"], Domain = ["geosite:ru-available-only-inside"], OutboundTag = Global.DirectTag, Remarks = "Ресурсы России напрямую" };
        RulesItem[] blocked =
        [
            new() { Ip = ["1.0.0.1", "1.1.1.1", "8.8.8.8", "8.8.4.4"], OutboundTag = Global.ProxyTag, Remarks = "DNS через прокси" },
            new() { Port = "50000-65535", Network = "udp", OutboundTag = Global.ProxyTag, Remarks = "Голос Discord через прокси" },
            new() { Ip = ["geoip:ru-blocked"], OutboundTag = Global.ProxyTag, Remarks = "Заблокированные сети через прокси" },
            new() { Domain = ["geosite:ru-blocked"], OutboundTag = Global.ProxyTag, Remarks = "Заблокированные домены через прокси" },
            FinalRule(Global.DirectTag),
        ];
        RulesItem[] zapret =
        [
            new()
            {
                Remarks = "YouTube напрямую (zapret)",
                OutboundTag = Global.DirectTag,
                Domain =
                [
                    "domain:youtube.com", "domain:youtu.be", "domain:yt.be", "domain:googlevideo.com", "domain:ytimg.com",
                    "domain:ggpht.com", "domain:youtube-nocookie.com", "domain:youtubekids.com",
                    "full:youtubei.googleapis.com", "full:youtube.googleapis.com", "full:youtubeembeddedplayer.googleapis.com",
                    "full:yt3.googleusercontent.com", "full:wide-youtube.l.google.com", "full:youtube-ui.l.google.com",
                    "full:yt-video-upload.l.google.com", "full:ytimg.l.google.com",
                ],
            },
            new()
            {
                Remarks = "Discord напрямую (zapret)",
                OutboundTag = Global.DirectTag,
                Domain =
                [
                    "domain:discord.com", "domain:discord.gg", "domain:discord.media", "domain:discordapp.com", "domain:discordapp.net",
                    "domain:dis.gd", "domain:discordstatus.com", "full:discord-attachments-uploads-prd.storage.googleapis.com",
                ],
            },
            new()
            {
                Remarks = "UDP приложения Discord напрямую (TUN, zapret)",
                OutboundTag = Global.DirectTag,
                InboundTag = ["tun"],
                Network = "udp",
                Process = ["Discord.exe", "DiscordPTB.exe", "DiscordCanary.exe"],
            },
        ];
        return
        [
            Fallback(),
            Create("qol-ruv1-all", "RUv1-Всё", false, [.. common, FinalRule(Global.ProxyTag)]),
            Create("qol-ruv1-except-ru", "RUv1-Всё, кроме РФ", true,
                [torrent, .. common, russia, FinalRule(Global.ProxyTag)]),
            Create("qol-ruv1-blocked", "RUv1-Заблокированное", true,
                [torrent, .. common, .. blocked]),
            Create(ZapretExceptRuId, "RUv1-Всё, кроме РФ · zapret", true,
                [torrent, .. common, .. zapret, russia, FinalRule(Global.ProxyTag)]),
            Create(ZapretBlockedId, "RUv1-Заблокированное · zapret", true,
                [torrent, .. common, .. zapret, .. blocked]),
        ];
    }

    private static RoutingItem Create(string id, string name, bool resolve, RulesItem[] rules)
    {
        foreach (var rule in rules)
        {
            rule.Id = Utils.GetGuid(false);
        }
        return new RoutingItem
        {
            Id = id,
            Remarks = name,
            DomainStrategy = resolve ? Global.IPOnDemand : Global.AsIs,
            RuleNum = rules.Length,
            RuleSet = JsonUtils.Serialize(rules, false),
        };
    }

    private static RulesItem FinalRule(string outbound) =>
        new() { Port = "0-65535", OutboundTag = outbound,
            Remarks = outbound == Global.DirectTag ? "Остальное напрямую" : "Остальное через прокси" };

    private static bool CompareRules(string? stored, string? original)
    {
        static string? WithoutIds(string? json)
        {
            var rules = JsonUtils.Deserialize<List<RulesItem>>(json);
            if (rules is null)
            {
                return null;
            }
            foreach (var rule in rules)
            {
                rule.Id = string.Empty;
            }
            return JsonUtils.Serialize(rules);
        }

        var expected = WithoutIds(original);
        return expected != null && WithoutIds(stored) == expected;
    }
}
