using System.Diagnostics;
using System.Text.RegularExpressions;

namespace v2rayN.Desktop.Common;

[SupportedOSPlatform("windows")]
internal static class ZapretTunCompatibility
{
    private static readonly Regex StrategyLaunch = new(
        """^[ \t]*start[ \t]+"[^"\r\n]*"[ \t]+/min[ \t]+"%BIN%(?<core>winws2?\.exe)"(?=[ \t]+--)""",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CustomCapture = new(
        """--wf-(?:iface|raw|raw-filter)(?==|[ \t\r\n"]|$)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal sealed record Adapter(int Index, string Name)
    {
        public override string ToString() => $"{Name} (№ {Index})";
    }

    internal static async Task<Adapter[]> GetPhysicalAdaptersAsync()
    {
        const string script = """
            $ProgressPreference = 'SilentlyContinue'
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            Get-NetAdapter -Physical | Where-Object Status -eq Up | ForEach-Object {
                '{0}{1}{2}' -f $_.ifIndex, [char]9, $_.Name
            }
            """;
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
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
            var fields = line.TrimEnd('\r').Split('\t', 2);
            if (fields.Length == 2 && int.TryParse(fields[0], out var index) && index > 0)
            {
                adapters.Add(new(index, fields[1]));
            }
        }
        return [.. adapters.OrderBy(adapter => adapter.Name)];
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
