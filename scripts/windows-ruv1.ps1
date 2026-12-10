function Add-BundledRussianRules([string]$Bin, [string]$Work, [string]$PackageDir) {
    $manifestPath = Join-Path $PSScriptRoot '../v2rayN/ServiceLib/Sample/ruv1-release.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $release = $manifest.tag
    $releasedAt = ([datetimeoffset]$manifest.releasedAt).UtcDateTime
    $source = "https://github.com/runetfreedom/russia-v2ray-rules-dat/releases/download/$release"
    foreach ($file in $manifest.sha256.PSObject.Properties) {
        $name = $file.Name
        $path = if ($PackageDir) {
            Join-Path $PackageDir $name
        } else {
            $download = Join-Path $Work "ruv1-$name"
            Invoke-WebRequest -UseBasicParsing -TimeoutSec 120 -Uri "$source/$name" -OutFile $download
            $download
        }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $file.Value) {
            throw "Unexpected SHA-256 for Runetfreedom $release/$name."
        }
        if ($name -eq 'sing-box.zip') {
            $srsArchive = $path
        } else {
            $dest = Join-Path $Bin "ruv1-bundled-$name"
            [IO.File]::Copy($path, $dest)
            [IO.File]::SetLastWriteTimeUtc($dest, $releasedAt)
        }
    }

    $srsDirectory = Join-Path $Bin 'srss/ruv1'
    $null = [IO.Directory]::CreateDirectory($srsDirectory)
    $archive = [IO.Compression.ZipFile]::OpenRead($srsArchive)
    try {
        foreach ($tag in 'geoip-private', 'geoip-ru', 'geoip-ru-blocked', 'geosite-private',
            'geosite-category-ads-all', 'geosite-ru-available-only-inside', 'geosite-ru-blocked') {
            $type = $tag.Split('-')[0]
            $entry = $archive.GetEntry("rule-set-$type/$tag.srs")
            if (!$entry -or $entry.Length -le 10) {
                throw "Runetfreedom $release is missing rule set $tag."
            }
            $dest = Join-Path $srsDirectory "$tag.srs"
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest)
            [IO.File]::SetLastWriteTimeUtc($dest, $releasedAt)
        }
    }
    finally {
        $archive.Dispose()
    }
}
