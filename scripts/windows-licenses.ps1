function Write-WindowsPackageLicenses([string]$Stage, [string]$AssetsFile) {
    $licenses = Join-Path $Stage 'licenses'
    $sources = [ordered]@{
        Avalonia = 'https://raw.githubusercontent.com/AvaloniaUI/Avalonia/d3c867a9e2de379249b03dbeb3495bd7f076a81a/licence.md'
        'AvaloniaEdit' = 'https://raw.githubusercontent.com/AvaloniaUI/AvaloniaEdit/86fdebec4cff7affb0e14c7885df71d28edce777/LICENSE'
        'Avalonia-DataGrid' = 'https://raw.githubusercontent.com/AvaloniaUI/Avalonia.Controls.DataGrid/1e12211eb0c52a09e314ca57a344147c37d0a26c/licence.md'
        CliWrap = 'https://raw.githubusercontent.com/Tyrrrz/CliWrap/45819e3bc44d9be4d778e91a0ec5cf6a5176de56/License.txt'
        DialogHost = 'https://raw.githubusercontent.com/AvaloniaUtils/DialogHost.Avalonia/7e9917291582f3cf9d75f67fd5b94bbfe97a64e4/LICENSE'
        MicroCom = 'https://raw.githubusercontent.com/kekekeks/MicroCom/76785efcafd91b5902fd19dd11145f6dd655b7b4/LICENSE'
        NLog = 'https://raw.githubusercontent.com/NLog/NLog/b058028290f245d12c30cb2910c2a574558ed9c6/LICENSE.txt'
        ReactiveUI = 'https://raw.githubusercontent.com/reactiveui/reactiveui/9e7839c2034cc61d98f908bdf644363b9a6cc214/LICENSE'
        'ReactiveUI-Avalonia' = 'https://raw.githubusercontent.com/reactiveui/ReactiveUI.Avalonia/d207663b098cdbac9ee7bfd214f1221083766c3a/LICENSE'
        'ReactiveUI-Primitives' = 'https://raw.githubusercontent.com/reactiveui/Primitives/2a8b66d0a18ce590e2551e9fcafbaf55b34f40e5/LICENSE'
        Splat = 'https://raw.githubusercontent.com/reactiveui/splat/8cfe76a7b7023f4c1be72113a20cff2b7d77ee96/LICENSE'
        SQLitePCLRaw = 'https://raw.githubusercontent.com/ericsink/SQLitePCL.raw/f3f967adafad853375597a6387cacb7573c5b343/LICENSE.TXT'
        'SQLite-Unofficial' = 'https://raw.githubusercontent.com/autorepobot/SQLite-Nuget-Unofficial/main/LICENSE'
        TaskScheduler = 'https://raw.githubusercontent.com/dahall/TaskScheduler/8f4803cf060b35f8299db26b45bfd6ff0f599c3c/license.md'
        'Tmds-DBus' = 'https://raw.githubusercontent.com/tmds/Tmds.DBus/b4a7fed0b878f74cb54f7cca84d2889af4e596ba/COPYING'
        YamlDotNet = 'https://raw.githubusercontent.com/aaubry/YamlDotNet/748334a8fa7c227740018b284b71ad95cc6b7fc7/LICENSE.txt'
        ZXing = 'https://raw.githubusercontent.com/micjahn/ZXing.Net/master/COPYING'
        'GlobalHotKeys' = 'https://raw.githubusercontent.com/2dust/GlobalHotKeys/162d401dfe0140b41d1fa349b9aadb4060e739b1/LICENSE'
        Xray = 'https://raw.githubusercontent.com/XTLS/Xray-core/701af60772cda123492f86e383e1fdba066614a9/LICENSE'
        'sing-box' = 'https://raw.githubusercontent.com/SagerNet/sing-box/7054cac5124465ffdb145870d7c01885566711b1/LICENSE'
        mihomo = 'https://raw.githubusercontent.com/MetaCubeX/mihomo/e26714a181ac0e2fa803453c0a8e9a9ce94e31cb/LICENSE'
        Cronet = 'https://raw.githubusercontent.com/SagerNet/cronet-go/0d28acc44093/LICENSE'
        NaiveProxy = 'https://raw.githubusercontent.com/SagerNet/naiveproxy/72a06c9fca0e2d228588c7f3074bf7efff3ff686/LICENSE'
        Go = 'https://raw.githubusercontent.com/golang/go/go1.27.2/LICENSE'
        'Loyalsoldier-geoip' = 'https://raw.githubusercontent.com/Loyalsoldier/geoip/master/LICENSE'
        'Loyalsoldier-v2ray-rules-dat' = 'https://raw.githubusercontent.com/Loyalsoldier/v2ray-rules-dat/master/LICENSE'
        'MetaCubeX-meta-rules-dat' = 'https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/master/LICENSE'
        'Runetfreedom-RUv1' = 'https://raw.githubusercontent.com/runetfreedom/russia-v2ray-rules-dat/f175e3f94891dbc1bb88edfc2d9d85f5a9051a23/LICENSE'
    }

    foreach ($source in $sources.GetEnumerator()) {
        Invoke-WebRequest -UseBasicParsing -TimeoutSec 20 -Uri $source.Value -OutFile (Join-Path $licenses "LICENSE-$($source.Key).txt")
    }

    $wintunPackage = Join-Path (Split-Path -Parent $Stage) 'wintun-0.14.1.zip'
    Invoke-WebRequest -UseBasicParsing -TimeoutSec 20 -Uri 'https://www.wintun.net/builds/wintun-0.14.1.zip' -OutFile $wintunPackage
    $wintun = [IO.Compression.ZipFile]::OpenRead($wintunPackage)
    try {
        $driver = $wintun.GetEntry('wintun/bin/amd64/wintun.dll').Open()
        try {
            if ((Get-FileHash -InputStream $driver).Hash -ne (Get-FileHash -LiteralPath "$Stage/bin/xray/wintun.dll").Hash) {
                throw 'The packaged Wintun DLL does not match the licensed upstream binary.'
            }
        }
        finally {
            $driver.Dispose()
        }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($wintun.GetEntry('wintun/LICENSE.txt'), (Join-Path $licenses 'LICENSE-Wintun.txt'))
    }
    finally {
        $wintun.Dispose()
    }

    $assets = Get-Content -LiteralPath $AssetsFile -Raw | ConvertFrom-Json
    $packages = @($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object Name)
    $packages += @($assets.project.frameworks.PSObject.Properties | ForEach-Object {
        foreach ($runtime in $_.Value.downloadDependencies) {
            if ($runtime.version -match '^\[([^,]+), \1\]$') { "$($runtime.name)/$($Matches[1])" }
        }
    })
    $notices = [Collections.Generic.List[string]]::new()
    foreach ($package in $packages | Sort-Object -Unique) {
        $relative = $package.ToLowerInvariant()
        $directory = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object {
            Join-Path $_ $relative
        } | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (!$directory) {
            throw "NuGet package for license inventory not found: $package"
        }
        $manifest = Get-ChildItem -LiteralPath $directory -Filter '*.nuspec' -File | Select-Object -First 1
        $metadata = ([xml](Get-Content -LiteralPath $manifest.FullName -Raw)).package.metadata
        $notices.Add("=== $package ===")
        if ($metadata.repository.url) { $notices.Add("Source: $($metadata.repository.url) $($metadata.repository.commit)".TrimEnd()) }
        if ($metadata.copyright) { $notices.Add([string]$metadata.copyright) }
        if ($metadata.license.type -eq 'expression') { $notices.Add("License: $($metadata.license.'#text')") }
        foreach ($notice in Get-ChildItem -LiteralPath $directory -File | Where-Object Name -Match '^(license|licence|copying|notice|third-party-notices)(\.|$)') {
            $notices.Add("[$($notice.Name)]")
            $notices.Add((Get-Content -LiteralPath $notice.FullName -Raw))
        }
        $notices.Add('')
    }
    [IO.File]::WriteAllLines((Join-Path $licenses 'LICENSE-Dependencies.txt'), $notices, [Text.UTF8Encoding]::new($false))
}
