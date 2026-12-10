[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$OfficialPackage,
    [string]$OutputDir,
    [string]$DotNet = 'dotnet',
    [string]$RussianRulesPackageDir
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/scripts/windows-package.ps1"
. "$PSScriptRoot/scripts/windows-licenses.ps1"
. "$PSScriptRoot/scripts/windows-ruv1.ps1"
if (!$OutputDir) { $OutputDir = Join-Path $PSScriptRoot '..\v2rayN-qol-builds' }

function Publish-PackageFile([string]$Source, [string]$Destination) {
    $directory = Split-Path -Parent $Destination
    $null = [IO.Directory]::CreateDirectory($directory)
    $pending = Join-Path $directory ".$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::Copy($Source, $pending)
        if ([IO.File]::Exists($Destination)) {
            [IO.File]::Replace($pending, $Destination, [NullString]::Value)
        }
        else {
            [IO.File]::Move($pending, $Destination)
        }
    }
    finally {
        [IO.File]::Delete($pending)
    }
}

$status = git -C $PSScriptRoot status --porcelain --untracked-files=normal --ignore-submodules=none
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the Git checkout status.' }
$suffix = if ($status) { '-dirty' } else { '' }
$hash = git -C $PSScriptRoot rev-parse --short HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the Git commit.' }
$revision = git -C $PSScriptRoot rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the full Git commit.' }
$commitDate = git -C $PSScriptRoot show -s --format=%cs $revision
if ($LASTEXITCODE -ne 0 -or $commitDate -notmatch '^\d{4}-\d{2}-\d{2}$') { throw 'Cannot determine the Git commit date.' }
$props = [xml](Get-Content -LiteralPath "$PSScriptRoot/v2rayN/Directory.Build.props" -Raw)
$version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$officialZip = (Resolve-Path -LiteralPath $OfficialPackage).ProviderPath
if ((Get-FileHash -LiteralPath $officialZip -Algorithm SHA256).Hash -ne 'DEFB18A16DAC1D44659C30D0B8934F8B085CF540133574B892919EA29B083B00') {
    throw 'Use the official 7.25.6 Windows x64 Desktop ZIP that matches THIRD-PARTY.md.'
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
$archive = Join-Path $output "$version-qol+$hash$suffix.zip"
$latest = Join-Path $output 'latest\v2rayN-qol-latest.zip'
Assert-CleanZip $officialZip

$work = New-PackageTempDirectory
try {
    $stage = Join-Path $work 'publish'
    $official = Join-Path $work 'official'
    [IO.Compression.ZipFile]::ExtractToDirectory($officialZip, $official)
    $assets = Join-Path $official 'v2rayN-windows-64'
    if (!(Test-Path -LiteralPath "$assets/bin" -PathType Container) -or
        !(Test-Path -LiteralPath "$assets/AmazTool.exe" -PathType Leaf)) {
        throw "Use the official $version Windows x64 Desktop ZIP."
    }

    $project = Join-Path $PSScriptRoot 'v2rayN/v2rayN.Desktop/v2rayN.Desktop.csproj'
    # CallerFilePath is emitted into IL even when no PDB is generated.
    Push-Location -LiteralPath $PSScriptRoot
    try {
        & $DotNet publish $project -c Release -r win-x64 --self-contained true -o $stage `
            "-p:PathMap=$PSScriptRoot=/_/v2rayN-qol" -p:Deterministic=true -p:ContinuousIntegrationBuild=true `
            "-p:SourceRevisionId=$revision" "-p:QoLCopyrightYear=$($commitDate.Substring(0, 4))" `
            -p:DebugType=none -p:DebugSymbols=false -p:EnableSourceLink=false
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }
    } finally {
        Pop-Location
    }
    Copy-Item -LiteralPath "$assets/bin" -Destination $stage -Recurse
    foreach ($relative in 'EnableLoopback.exe', 'geoip-only-cn-private.dat', 'srss/geoip-cn.srs', 'srss/geosite-cn.srs', 'srss/geosite-geolocation-cn.srs') {
        [IO.File]::Delete((Join-Path "$stage/bin" $relative))
    }
    Add-BundledRussianRules "$stage/bin" $work $RussianRulesPackageDir
    Copy-Item -LiteralPath "$assets/AmazTool.exe" -Destination $stage
    foreach ($symbolFile in Get-ChildItem -LiteralPath $stage -Filter '*.pdb' -File -Recurse) {
        [IO.File]::Delete($symbolFile.FullName)
    }

    $licenses = Join-Path $stage 'licenses'
    $null = [IO.Directory]::CreateDirectory($licenses)
    Copy-Item -LiteralPath "$PSScriptRoot/LICENSE" -Destination $licenses
    Copy-Item -LiteralPath "$PSScriptRoot/THIRD-PARTY.md" -Destination "$licenses/LICENSE-ThirdPartySources.txt"
    Write-WindowsPackageLicenses $stage (Join-Path (Split-Path -Parent $project) 'obj/project.assets.json')

    foreach ($item in Get-ChildItem -LiteralPath $stage -Force -Recurse) {
        Assert-NoLink $item.FullName
        Assert-PackagePath $item.FullName.Substring($stage.Length + 1)
    }
    $candidate = Join-Path $work 'package.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $candidate, [IO.Compression.CompressionLevel]::Optimal, $false)
    Assert-CleanZip $candidate -RequireApp
    $currentHash = git -C $PSScriptRoot rev-parse --short HEAD
    if ($LASTEXITCODE -ne 0 -or $currentHash -ne $hash) { throw 'Git HEAD changed during the build.' }
    $currentStatus = git -C $PSScriptRoot status --porcelain --untracked-files=normal --ignore-submodules=none
    if ($LASTEXITCODE -ne 0 -or ($currentStatus -join "`n") -cne ($status -join "`n")) {
        throw 'The checkout status changed during the build.'
    }

    Publish-PackageFile $candidate $archive
    Publish-PackageFile $candidate $latest
    Write-Output $archive
    Write-Output $latest
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
