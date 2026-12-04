Add-Type -AssemblyName System.IO.Compression.FileSystem

function Assert-PackagePath([string]$Path) {
    $name = $Path.Replace('\', '/').TrimEnd('/')
    foreach ($segment in $name.Split('/')) {
        if ($segment -in '', '.', '..' -or $segment -match '[\x00-\x1f<>:"|?*]|[. ]$' -or
            $segment -match '^(CON|PRN|AUX|NUL|COM[1-9\u00B9\u00B2\u00B3]|LPT[1-9\u00B9\u00B2\u00B3])(\.|$)') {
            throw "Unsafe package path: $Path"
        }
        if ($segment -in 'guiConfigs', 'guiLogs', 'guiTemps', 'guiBackups', 'binConfigs', 'backups', 'cache', 'runetfreedom' -or
            $segment -match '\.(db3?|sqlite3?|ldb)([-.]|$)|\.(log|zip|7z|bak|ya?ml|toml|pac)$' -or
            ($segment -match '\.json$' -and $segment -notmatch '\.(deps|runtimeconfig)\.json$')) {
            throw "User data is not allowed in a package: $Path"
        }
    }
}

function Assert-CleanZip([string]$Path, [switch]$RequireApp, [switch]$AllowLegacyBuildFiles) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $entries = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $hasApp = $false
        foreach ($entry in $zip.Entries) {
            Assert-PackagePath $entry.FullName
            $name = $entry.FullName.Replace('\', '/').TrimEnd('/')
            if (!$entries.Add($name) -or (($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000 -or
                ($entry.ExternalAttributes -band 0x400) -ne 0) {
                throw "Duplicate entry or link in package: $($entry.FullName)"
            }
            if ($RequireApp -and $entry.Name -and
                $name -notmatch '^(licenses/LICENSE(?:-[^/]+\.txt)?|[^/]+\.(exe|dll|png|icns|(?:deps|runtimeconfig)\.json)|bin/(?:[^/]+/)*[^/]+\.(exe|dll|dat|mmdb|metadb|srs))$' -and
                !($AllowLegacyBuildFiles -and $name -match '^(LICENSE(?:-[^/]+\.txt)?|update\.ps1|scripts/windows-package\.ps1|(?:bin/(?:[^/]+/)*)?[^/]+\.pdb)$')) {
                throw "Unexpected file in package: $name"
            }
            if ($entry.FullName -ieq 'v2rayN.exe' -and $entry.Length -gt 0) {
                $hasApp = $true
            }
        }
        if ($RequireApp -and !$hasApp) {
            throw 'The ZIP must contain v2rayN.exe at its root.'
        }
    }
    finally {
        $zip.Dispose()
    }
}

function Assert-NoLink([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Cannot use a symlink or junction: $Path"
    }
}

function New-PackageTempDirectory {
    $path = Join-Path ([IO.Path]::GetTempPath()) "v2rayn-$([guid]::NewGuid().ToString('N'))"
    (New-Item -ItemType Directory -Path $path).FullName
}
