namespace ServiceLib.Services;

internal static class XrayBatchPreflight
{
    // Adapt v2rayN #10178 using the IP exceptions from Xray 701af60, common/geodata/consts.go.
    private static readonly IPNetwork[] _privateNetworks =
    [
        IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"), IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"), IPNetwork.Parse("192.0.2.0/24"), IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("198.18.0.0/15"), IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"), IPNetwork.Parse("224.0.0.0/3"), IPNetwork.Parse("::/127"),
        IPNetwork.Parse("fc00::/7"), IPNetwork.Parse("fe80::/10"), IPNetwork.Parse("ff00::/8"),
    ];

    internal static async Task<HashSet<ServerTestItem>> GetRejectedAsync(
        IEnumerable<ServerTestItem> items, string corePath, string? versionArg, CancellationToken ct)
    {
        var candidates = items.Where(item => IsUnencryptedVlessToPublicIp(item.Profile)).ToHashSet();
        if (candidates.Count == 0)
        {
            return candidates;
        }

        using var versionTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        versionTimeout.CancelAfter(TimeSpan.FromSeconds(2));
        var banner = await Utils.GetCliWrapOutput(corePath, versionArg, versionTimeout.Token);
        ct.ThrowIfCancellationRequested();
        return HasKnownTransportPolicy(banner) ? candidates : [];
    }

    // An older or custom core may accept these profiles. Keep its normal test path.
    internal static bool HasKnownTransportPolicy(string? banner) =>
        banner?.StartsWith("Xray 26.10.10 (", StringComparison.Ordinal) == true
        && banner.Split('\n', 2)[0].Contains(" 701af60 (", StringComparison.Ordinal);

    internal static bool IsUnencryptedVlessToPublicIp(ProfileItem profile)
    {
        if (profile.ConfigType != EConfigType.VLESS
            || profile.StreamSecurity is not (null or "" or Global.None)
            || profile.GetProtocolExtra().VlessEncryption is not (null or "" or Global.None))
        {
            return false;
        }

        // Leave DNS names and ambiguous IP spellings to the core.
        var address = profile.Address.TrimEx().Trim('[', ']');
        if (address.Contains('%') || !IPAddress.TryParse(address, out var ip)
            || (!address.Contains(':') && address != ip.ToString()))
        {
            return false;
        }

        ip = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        return !_privateNetworks.Any(network => network.Contains(ip));
    }
}
