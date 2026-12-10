using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace ServiceLib.Helper;

internal static class SubscriptionHwid
{
    private const string HappAddPrefix = "happ://add/";
    private static readonly Lazy<Guid?> _machineId = new(ReadMachineId);

    internal static bool IsHappLink(string? url) =>
        url?.TrimStart().StartsWith("happ://", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool TryUnwrapHappLink(string link, out Uri? uri)
    {
        uri = null;
        var value = link.Trim();
        if (!value.StartsWith(HappAddPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var target = value[HappAddPrefix.Length..];
        if (!target.StartsWith(Global.HttpsProtocol, StringComparison.OrdinalIgnoreCase))
        {
            target = Uri.UnescapeDataString(target);
        }
        if (!TryGetEndpoint(target, out var endpoint) || Utils.ParseQueryString(endpoint!.Query)["hwid"] is not null)
        {
            return false;
        }
        uri = endpoint;
        return true;
    }

    internal static bool TryGetEndpoint(string? url, out Uri? uri)
    {
        uri = null;
        return url is not null
            && url.StartsWith(Global.HttpsProtocol, StringComparison.OrdinalIgnoreCase)
            && !url.Any(c => char.IsControl(c) || c == '\\')
            && Uri.TryCreate(url, UriKind.Absolute, out uri)
            && uri.Host.IsNotEmpty();
    }

    internal static void AddDeviceHeaders(Dictionary<string, string> headers, Uri endpoint, bool providerScoped)
    {
        if (_machineId.Value is not { } machineId)
        {
            throw new SubscriptionHwidException(ResUI.SubHwidDeviceUnavailable);
        }

        headers["x-hwid"] = providerScoped
            ? DeriveProviderDeviceId(machineId, endpoint)
            : DeriveDeviceId(machineId);
        headers["x-device-os"] = "Windows";
        headers["x-ver-os"] = Environment.OSVersion.Version.ToString();
        headers["x-device-locale"] = CultureInfo.CurrentCulture.Name;
    }

    internal static string DeriveDeviceId(Guid machineId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"v2rayN QoL RU HWID v1:{machineId:D}")));

    internal static string DeriveProviderDeviceId(Guid machineId, Uri endpoint)
    {
        var host = endpoint.IdnHost.TrimEnd('.').ToLowerInvariant();
        return Convert.ToHexString(HMACSHA256.HashData(machineId.ToByteArray(),
            Encoding.UTF8.GetBytes($"v2rayN QoL RU provider HWID v1:{host}")));
    }

    private static Guid? ReadMachineId()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,
                Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
            using var key = registry.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return Guid.TryParse(key?.GetValue("MachineGuid") as string, out var guid) && guid != Guid.Empty
                ? guid : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal static void CheckResponse(HttpResponseMessage response)
    {
        if (IsTrue("x-hwid-max-devices-reached") || IsTrue("x-hwid-limit"))
        {
            throw new SubscriptionHwidException(ResUI.SubHwidDeviceLimit);
        }
        if (IsTrue("x-hwid-not-supported"))
        {
            throw new SubscriptionHwidException(ResUI.SubHwidRequired);
        }

        bool IsTrue(string name) => response.Headers.TryGetValues(name, out var values)
            && values.Any(value => value.Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsSameEndpointOrigin(Uri source, Uri target) =>
        target.Scheme == Uri.UriSchemeHttps && target.UserInfo.IsNullOrEmpty()
        && target.IdnHost.Equals(source.IdnHost, StringComparison.OrdinalIgnoreCase)
        && target.Port == source.Port;
}

internal sealed class SubscriptionHwidException(string message) : Exception(message);
