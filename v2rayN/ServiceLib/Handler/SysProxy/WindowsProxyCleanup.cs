using System.Globalization;
using System.Net.NetworkInformation;

namespace ServiceLib.Handler.SysProxy;

[SupportedOSPlatform("windows")]
public static class WindowsProxyCleanup
{
    public const string WatchArgument = "--watch-system-proxy";
    private static readonly Lazy<Mutex> MarkerLock = new(() =>
        new Mutex(false, $"v2rayN-proxy-{Utils.GetMd5(MarkerPath.ToUpperInvariant())}"));
    private static bool _watching;
    private static string MarkerPath => Utils.GetConfigPath("system-proxy-owner.json");

    public static bool LaunchWatcher { get; set; }

    public static void SetProxy(SystemProxyItem settings, string endpoint, string exceptions, int type)
    {
        WithMarkerLock(() =>
        {
            if (settings.EnableProxyExitCleanup && !settings.LeaveProxyOnExit)
            {
                try
                {
                    using var owner = Process.GetCurrentProcess();
                    var marker = new ProxyOwner(owner.Id, owner.StartTime.ToUniversalTime().Ticks, endpoint, type);
                    var temporary = MarkerPath + ".tmp";
                    File.WriteAllText(temporary, JsonUtils.Serialize(marker));
                    File.Move(temporary, MarkerPath, overwrite: true);
                    StartWatcher(marker);
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(nameof(WindowsProxyCleanup), ex);
                }
            }
            else
            {
                DeleteCurrentOwnership();
            }

            ProxySettingWindows.SetProxy(endpoint, exceptions, type);
        });
    }

    public static void Release(bool reset)
    {
        WithMarkerLock(() =>
        {
            var marker = ReadMarker();
            if (marker?.Pid != Environment.ProcessId || !IsOwnerAlive(marker))
            {
                return;
            }
            if (reset)
            {
                ProxySettingWindows.UnsetMatchingProxy(marker.Endpoint, marker.Type);
            }
            File.Delete(MarkerPath);
        });
    }

    public static void RecoverStale(int proxyPort, int pacPort)
    {
        WithMarkerLock(() =>
        {
            var marker = ReadMarker();
            if (marker != null && !IsOwnerAlive(marker) &&
                CanRecoverStaleEndpoint(marker.Endpoint, marker.Type, proxyPort, pacPort,
                    IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(address => address.Port)) &&
                !HasRunningLocalCore())
            {
                ProxySettingWindows.UnsetMatchingProxy(marker.Endpoint, marker.Type);
                File.Delete(MarkerPath);
            }
        });
    }

    private static bool HasRunningLocalCore()
    {
        var coreNames = CoreInfoManager.Instance.GetCoreInfo().SelectMany(info => info.CoreExes ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var binDirectory = Path.TrimEndingDirectorySeparator(Utils.GetBinPath("")) + Path.DirectorySeparatorChar;
        var processes = Process.GetProcesses();
        try
        {
            foreach (var process in processes)
            {
                if (!coreNames.Contains(process.ProcessName) || process.HasExited)
                {
                    continue;
                }

                // If Windows denies access, leave the proxy and its marker alone.
                var path = process.MainModule?.FileName;
                if (string.IsNullOrEmpty(path) || path.StartsWith(binDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    internal static bool CanRecoverStaleEndpoint(string endpoint, int type, int proxyPort, int pacPort,
        IEnumerable<int> listeningPorts)
    {
        if (listeningPorts.Any(port => port == proxyPort || (type == 4 && port == pacPort)))
        {
            return false;
        }

        if (type == 4)
        {
            return Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.IsLoopback &&
                uri.Scheme == Uri.UriSchemeHttp && uri.Port == pacPort && uri.AbsolutePath == "/pac";
        }

        return type == 2 && endpoint.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            is { Length: > 0 } parts && parts.All(part =>
            {
                var separator = part.IndexOf('=');
                var address = part[(separator + 1)..];
                if (!address.Contains("://", StringComparison.Ordinal))
                {
                    address = $"http://{address}";
                }
                return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Port == proxyPort;
            });
    }

    public static void Watch(int pid, long startedAt)
    {
        try
        {
            using var owner = Process.GetProcessById(pid);
            if (owner.StartTime.ToUniversalTime().Ticks == startedAt)
            {
                owner.WaitForExit();
            }
        }
        catch (ArgumentException)
        {
            // The owner can exit before the watcher opens a handle to it.
        }
        catch (InvalidOperationException)
        {
            // The owner exited while the watcher was opening its handle.
        }

        WithMarkerLock(() =>
        {
            var marker = ReadMarker();
            if (marker?.Pid == pid && marker.StartedAt == startedAt)
            {
                ProxySettingWindows.UnsetMatchingProxy(marker.Endpoint, marker.Type);
                File.Delete(MarkerPath);
            }
        });
    }

    private static void StartWatcher(ProxyOwner marker)
    {
        if (_watching || !LaunchWatcher || Environment.ProcessPath is not { } exe
            || !Path.GetFileName(exe).Equals("v2rayN.exe", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var startInfo = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        startInfo.ArgumentList.Add(WatchArgument);
        startInfo.ArgumentList.Add(marker.Pid.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(marker.StartedAt.ToString(CultureInfo.InvariantCulture));
        try
        {
            using var watcher = Process.Start(startInfo);
            _watching = watcher != null;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(WindowsProxyCleanup), ex);
        }
    }

    private static bool IsOwnerAlive(ProxyOwner marker)
    {
        try
        {
            using var owner = Process.GetProcessById(marker.Pid);
            return owner.StartTime.ToUniversalTime().Ticks == marker.StartedAt && !owner.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static ProxyOwner? ReadMarker() => File.Exists(MarkerPath)
        ? JsonUtils.Deserialize<ProxyOwner>(File.ReadAllText(MarkerPath))
        : null;

    private static void DeleteCurrentOwnership()
    {
        if (ReadMarker()?.Pid == Environment.ProcessId)
        {
            File.Delete(MarkerPath);
        }
    }

    private static void WithMarkerLock(Action action)
    {
        try
        {
            var mutex = MarkerLock.Value;
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
                {
                    return;
                }
            }
            catch (AbandonedMutexException)
            {
                // The lock was acquired; the marker remains atomic even after a crash.
            }
            try
            {
                action();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(WindowsProxyCleanup), ex);
        }
    }

    private sealed record ProxyOwner(int Pid, long StartedAt, string Endpoint, int Type);
}
