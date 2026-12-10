using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace v2rayN.Desktop.Common;

internal static class ZapretTunCompatibility
{
    private static readonly Regex StrategyLaunch = new(
        """^[ \t]*start[ \t]+"[^"\r\n]*"[ \t]+/min[ \t]+"%BIN%(?<core>winws2?\.exe)"(?=[ \t]+--)""",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CustomCapture = new(
        """--wf-(?:iface|raw|raw-filter)(?==|[ \t\r\n"]|$)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string PowerShellPath => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    internal sealed record Adapter(Guid Id, int Index, string Name)
    {
        public override string ToString() => $"{Name} (№ {Index})";
    }

    [SupportedOSPlatform("windows")]
    internal static async Task<Adapter[]> GetPhysicalAdaptersAsync()
    {
        const string script = """
            $ProgressPreference = 'SilentlyContinue'
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            Get-NetAdapter -Physical | Where-Object Status -eq Up | ForEach-Object {
                '{0}{1}{2}{1}{3}' -f $_.InterfaceGuid, [char]9, $_.ifIndex, $_.Name
            }
            """;
        var startInfo = new ProcessStartInfo(PowerShellPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("PowerShell не запустился.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var output = process.StandardOutput.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
            throw new TimeoutException("Windows не вернула список адаптеров вовремя.");
        }
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("Windows не вернула список адаптеров.");
        }

        var adapters = new List<Adapter>();
        foreach (var line in (await output).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\t', 3);
            if (fields.Length == 3 && Guid.TryParse(fields[0], out var id) && id != Guid.Empty
                && int.TryParse(fields[1], out var index) && index > 0)
            {
                adapters.Add(new(id, index, fields[2]));
            }
        }
        return [.. adapters.OrderBy(adapter => adapter.Name)];
    }

    internal enum ServiceBindingResult { Success, NotTunStrategy, Cancelled, Failed }

    [SupportedOSPlatform("windows")]
    internal static async Task<ServiceBindingResult> ConfigureServiceBindingAsync(Guid? adapterId)
    {
        using var resource = typeof(ZapretTunCompatibility).Assembly.GetManifestResourceStream("ZapretServiceBinding.ps1")
            ?? throw new InvalidOperationException("Не найден сценарий настройки службы zapret.");
        using var reader = new StreamReader(resource);
        var script = await reader.ReadToEndAsync();
        var arguments = adapterId is Guid id ? $"-AdapterId '{id:D}'" : "-Remove";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes($"& {{\n{script}\n}} {arguments}"));
        var startInfo = new ProcessStartInfo(PowerShellPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
        };
        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("PowerShell не запустился.");
            await process.WaitForExitAsync();
            return process.ExitCode switch
            {
                0 => ServiceBindingResult.Success,
                2 => ServiceBindingResult.NotTunStrategy,
                _ => ServiceBindingResult.Failed,
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return ServiceBindingResult.Cancelled;
        }
    }

    internal static async Task<string> CreateStrategyCopyAsync(string source, int interfaceIndex)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(source))!;
        if (interfaceIndex <= 0 || !Path.GetExtension(source).Equals(".bat", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(Path.Combine(directory, "service.bat")))
        {
            throw new InvalidDataException("Выберите .bat-файл стратегии в распакованной папке Flowseal.");
        }

        // The command is ASCII. Use a one-to-one encoding to preserve the rest of the batch file byte for byte.
        var original = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(source));
        var launches = StrategyLaunch.Matches(original);
        if (launches.Count != 1 || !File.Exists(Path.Combine(directory, "bin", launches[0].Groups["core"].Value)))
        {
            throw new InvalidDataException("Не найдена команда запуска winws в стратегии Flowseal.");
        }
        if (CustomCapture.IsMatch(original))
        {
            throw new InvalidDataException("В стратегии уже есть свой фильтр захвата. Выберите исходный .bat без привязки.");
        }

        var launch = launches[0];
        var index = interfaceIndex.ToString(CultureInfo.InvariantCulture);
        // winws2 can match the interface without assuming a WinDivert sub-interface number.
        var argument = launch.Groups["core"].Value.Equals("winws2.exe", StringComparison.OrdinalIgnoreCase)
            ? $" --wf-raw-filter=ifIdx={index}"
            : $" --wf-iface={index}";
        var bytes = Encoding.Latin1.GetBytes(original.Insert(launch.Index + launch.Length, argument));
        var destination = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(source)} (TUN {index}).bat");
        if (File.Exists(destination) && (await File.ReadAllBytesAsync(destination)).AsSpan().SequenceEqual(bytes))
        {
            return destination;
        }

        var temporary = Path.Combine(directory, $".qol-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes);
            File.Move(temporary, destination);
            return destination;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
