#requires -Version 7.0
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $dest = Join-Path $PWD "artifacts/portable-$([Guid]::NewGuid().ToString('N'))"
    dotnet publish src/Luna.App -c Release -r win-x64 --self-contained true -o $dest --disable-build-servers -m:1 -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw "publish failed" }
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
    $deps = Get-Content "$dest/Luna.deps.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($pack in 'Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64') {
        $entry = $deps.libraries.Keys | Where-Object { $_ -like "*$pack/*" } | Select-Object -First 1
        if (!$entry) { throw "Missing $pack version" }
        $version = $entry.Split('/')[-1]
        $notices = Get-ChildItem "$cache/$pack/$version/" -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)'
        if (!$notices) { throw "No license for $pack" }
        foreach ($notice in $notices) {
            Copy-Item $notice.FullName "$dest/$pack-$($notice.Name)"
        }
    }
    Copy-Item README.md $dest
    Copy-Item docs $dest -Recurse
    $zip = Join-Path $PWD 'artifacts/Luna-0.2.0-win-x64.zip'
    if (Test-Path $zip) { throw "Move the previous archive before packaging again." }
    [IO.Compression.ZipFile]::CreateFromDirectory($dest, $zip)
    Get-FileHash $zip -Algorithm SHA256
    Write-Output $dest
}
finally { Pop-Location }
