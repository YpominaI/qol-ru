function Add-BundledRussianRules([string]$Bin, [string]$Work, [string]$PackageDir) {
    $release = '202612061225'
    $releasedAt = [datetime]::new(2026, 12, 6, 12, 25, 0, [DateTimeKind]::Utc)
    $source = "https://github.com/runetfreedom/russia-v2ray-rules-dat/releases/download/$release"
    $files = @{
        'geoip.dat' = 'CD133983C7D65F08987B16B7E838B04E385DCEBCEC3F8D9AF87AA5192B989742'
        'geosite.dat' = '15AE00AB0B15D3D835A71FF9A55D26A39DA50E66AFFA35AF81692CEB292B6B78'
        'sing-box.zip' = 'D84A77234F8D2300B51809ACD782D75E42C9D4F5DDC9A783857BEF6CFF38E764'
    }

    foreach ($name in $files.Keys) {
        $path = if ($PackageDir) {
            Join-Path $PackageDir $name
        } else {
            $download = Join-Path $Work "ruv1-$name"
            Invoke-WebRequest -UseBasicParsing -TimeoutSec 120 -Uri "$source/$name" -OutFile $download
            $download
        }
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $files[$name]) {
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
