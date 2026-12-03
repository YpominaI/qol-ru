[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)] [string]$Package,
    [string]$InstallDir
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/scripts/windows-package.ps1"
if (!$InstallDir) { $InstallDir = $PSScriptRoot }

function Assert-AppStopped {
    $running = @()
    foreach ($process in Get-CimInstance -ClassName Win32_Process) {
        if ($process.Name -notmatch '^(v2rayN|xray|v2ray|clash|mihomo(-windows-.*)?|sing-box(-client)?|hysteria(-windows-amd64)?|naive(proxy)?|tuic(-client)?|juicity(-client)?|brook(_windows_amd64)?|overtls(-bin)?|shadowquic|mieru)\.exe$') {
            continue
        }

        $description = "$($process.Name) (PID $($process.ProcessId))"
        $path = $process.ExecutablePath
        if ([string]::IsNullOrWhiteSpace($path)) {
            $running += "$description - executable path unavailable (check permissions)"
        }
        elseif ($path.StartsWith($installPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            $running += "$description - $path"
        }
    }
    if ($running.Count) {
        throw "Close v2rayN (including the tray) and its cores before updating. Blocking processes: $($running -join '; ')."
    }
}

$archive = (Resolve-Path -LiteralPath $Package).ProviderPath
$install = (Resolve-Path -LiteralPath $InstallDir).ProviderPath
Assert-NoLink $install
if (!(Test-Path -LiteralPath (Join-Path $install 'v2rayN.exe') -PathType Leaf)) {
    throw 'InstallDir must be the existing v2rayN folder.'
}
$localData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'v2rayN'
$installPrefix = $install.TrimEnd('\') + '\'
Assert-AppStopped
Assert-CleanZip $archive -RequireApp -AllowLegacyBuildFiles

$dataRoot = $install
$localSetting = $env:V2RAYN_LOCAL_APPLICATION_DATA_V2
if ($null -eq $localSetting) {
    $localSetting = [Environment]::GetEnvironmentVariable('V2RAYN_LOCAL_APPLICATION_DATA_V2', 'User')
}
if ($null -eq $localSetting) {
    $localSetting = [Environment]::GetEnvironmentVariable('V2RAYN_LOCAL_APPLICATION_DATA_V2', 'Machine')
}
if ($localSetting -eq '1') {
    $dataRoot = $localData
}
$configs = Join-Path $dataRoot 'guiConfigs'
$backups = Join-Path $install 'backups'
$mutex = [Threading.Mutex]::new($false, 'Local\v2rayN-QoL-update')
$locked = $false
$work = $null
$pendingBackup = $null
$keepWork = $false
try {
    try { $locked = $mutex.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another v2rayN update is in progress.' }

    $work = New-PackageTempDirectory
    $stage = Join-Path $work 'files'
    $originals = Join-Path $work 'originals'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $stage)
    $files = @(Get-ChildItem -LiteralPath $stage -File -Force -Recurse)
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($stage.Length + 1)
        Assert-PackagePath $relative
        $target = Join-Path $install $relative
        Assert-NoLink $target
        if ($target -ieq $archive -or [IO.Directory]::Exists($target)) {
            throw "Cannot replace: $target"
        }
        for ($parent = Split-Path -Parent $target; $parent -ine $install; $parent = Split-Path -Parent $parent) {
            Assert-NoLink $parent
            if ([IO.File]::Exists($parent)) { throw "Expected a directory: $parent" }
        }
        if ([IO.File]::Exists($target)) {
            $original = Join-Path $originals $relative
            $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $original))
            [IO.File]::Copy($target, $original)
        }
    }

    Assert-AppStopped
    Assert-NoLink $backups
    Assert-NoLink $dataRoot
    Assert-NoLink $configs
    if (Test-Path -LiteralPath $configs) {
        foreach ($item in Get-ChildItem -LiteralPath $configs -Force -Recurse) { Assert-NoLink $item.FullName }
        $null = [IO.Directory]::CreateDirectory($backups)
        $stamp = [DateTime]::UtcNow.ToString('yyyy-MM-dd_HH-mm-ss.fffffff', [Globalization.CultureInfo]::InvariantCulture)
        $pendingBackup = Join-Path $backups ".$stamp.pending"
        $null = [IO.Directory]::CreateDirectory($pendingBackup)
        Copy-Item -LiteralPath $configs -Destination $pendingBackup -Recurse -Force
        [IO.Directory]::Move($pendingBackup, (Join-Path $backups $stamp))
        $pendingBackup = $null
    }

    Assert-AppStopped
    $written = [Collections.Generic.List[string]]::new()
    try {
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($stage.Length + 1)
            $target = Join-Path $install $relative
            $parent = Split-Path -Parent $target
            $null = [IO.Directory]::CreateDirectory($parent)
            $pending = Join-Path $parent ".$([guid]::NewGuid().ToString('N')).tmp"
            try {
                [IO.File]::Copy($file.FullName, $pending)
                if ([IO.File]::Exists($target)) { [IO.File]::Replace($pending, $target, [NullString]::Value) }
                else { [IO.File]::Move($pending, $target) }
                $written.Add($relative)
            }
            finally {
                [IO.File]::Delete($pending)
            }
        }
    }
    catch {
        foreach ($relative in $written) {
            try {
                $target = Join-Path $install $relative
                $original = Join-Path $originals $relative
                if ([IO.File]::Exists($original)) { [IO.File]::Copy($original, $target, $true) }
                else { [IO.File]::Delete($target) }
            }
            catch { $keepWork = $true }
        }
        if ($keepWork) { Write-Warning "Could not restore every file. Original files are in $originals." }
        throw
    }

    if (Test-Path -LiteralPath $backups -PathType Container) {
        Get-ChildItem -LiteralPath $backups -Directory -Force |
            Where-Object {
                $_.Name -match '^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.\d{7}$' -and
                !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
                (Test-Path -LiteralPath (Join-Path $_.FullName 'guiConfigs') -PathType Container)
            } | Sort-Object Name -Descending | Select-Object -Skip 10 |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Continue }
    }
    Write-Output "Updated: $install"
}
finally {
    if ($pendingBackup -and (Test-Path -LiteralPath $pendingBackup)) {
        Remove-Item -LiteralPath $pendingBackup -Recurse -Force -ErrorAction Continue
    }
    if ($work -and !$keepWork) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction Continue }
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
