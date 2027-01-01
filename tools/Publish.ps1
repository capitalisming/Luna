#requires -Version 5.1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    # Only committed files may reach the archive.
    if (git status --porcelain) { throw 'Commit or remove local changes before packaging.' }
    $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $zip = Join-Path $PWD "artifacts/Luna-$version-win-x64.zip"
    $setup = Join-Path $PWD 'artifacts/LunaSetup.exe'
    if ((Test-Path $zip) -or (Test-Path $setup)) { throw 'Move the previous archive and installer before packaging again.' }
    $inno = "$env:LOCALAPPDATA\Programs\Inno Setup 6", "${env:ProgramFiles(x86)}\Inno Setup 6" |
        ForEach-Object { Join-Path $_ 'ISCC.exe' } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (!$inno) { throw 'Install Inno Setup 6.7.3 or later, see docs/PACKAGING.md.' }
    # One top folder, so that extracting into Downloads does not mix Luna with other files.
    $root = Join-Path $PWD "artifacts/portable-$([Guid]::NewGuid().ToString('N'))"
    $dest = Join-Path $root 'Luna'
    dotnet publish src/Luna.App -c Release -r win-x64 --self-contained true -o $dest --disable-build-servers -m:1 -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
    foreach ($file in Get-ChildItem $dest -Filter 'Luna*' -File) {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        foreach ($text in [Text.Encoding]::UTF8.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)) {
            foreach ($path in $PWD.Path, $HOME) {
                if ($text.IndexOf($path, [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "$($file.Name) contains a local path" }
            }
        }
    }
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
    $libraries = (Get-Content "$dest/Luna.deps.json" -Raw | ConvertFrom-Json).libraries.PSObject.Properties.Name
    foreach ($pack in 'Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64') {
        $entry = $libraries | Where-Object { $_ -like "*$pack/*" } | Select-Object -First 1
        if (!$entry) { throw "Missing $pack version" }
        $runtime = $entry.Split('/')[-1]
        $notices = Get-ChildItem "$cache/$pack/$runtime/" -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)'
        if (!$notices) { throw "No license for $pack" }
        foreach ($notice in $notices) { Copy-Item $notice.FullName "$dest/$pack-$($notice.Name)" }
    }
    # The runtime packs lack the notices for WPF and Windows Forms and the terms of the native files.
    Copy-Item licenses $dest -Recurse
    # The package has no docs folder, so links in its texts lead to the same version on GitHub.
    $site = 'https://github.com/capitalisming/Luna'
    foreach ($doc in 'LICENSE', 'README.md', 'README.ru.md', 'CHANGELOG.md', 'THIRD-PARTY-NOTICES.md') {
        $text = [IO.File]::ReadAllText("$PWD/$doc")
        $text = $text -replace '\]\((?!https?:|#|LICENSE|licenses/)', "]($site/blob/v$version/" -replace '(src|srcset)="(?!https?:)', "`$1=`"$site/raw/v$version/"
        [IO.File]::WriteAllText("$dest/$doc", $text)
    }
    # CreateFromDirectory writes backslashes into the archive on Windows PowerShell 5.1.
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        foreach ($file in Get-ChildItem $root -Recurse -File) {
            $name = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name) | Out-Null
        }
    }
    finally { $archive.Dispose() }
    # The installer holds the same folder as the archive.
    & $inno /Qp "/DVersion=$version" "/DSource=$dest" "/O$(Split-Path $setup)" installer/Luna.iss
    if ($LASTEXITCODE -ne 0) { throw 'installer failed' }
    foreach ($file in $setup, $zip) {
        $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
        [IO.File]::WriteAllText("$file.sha256", "$hash  $(Split-Path $file -Leaf)`n")
        Write-Output "$hash  $file"
    }
}
finally { Pop-Location }
