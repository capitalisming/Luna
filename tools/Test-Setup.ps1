#requires -Version 5.1
# Installs, updates and removes LunaSetup.exe for real in the current user's profile. Meant for CI.
# -Previous takes the setup of a released older version and adds the update from it.
param([string]$Setup, [string]$Zip, [string]$Previous, [switch]$OnThisPc)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$local = [Environment]::GetFolderPath('LocalApplicationData')
$dir = Join-Path $local 'Programs\Luna'
$exe = Join-Path $dir 'Luna.exe'
$data = Join-Path $local 'Luna'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Luna.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Luna.lnk'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstall = 'Software\Microsoft\Windows\CurrentVersion\Uninstall'

function Get-Entry($roots) {
    foreach ($root in $roots) {
        Get-ChildItem $root -ErrorAction SilentlyContinue | Where-Object { $_.GetValue('DisplayName') -match '^Luna($| version )' }
    }
}
function Get-UserEntry { Get-Entry "HKCU:\$uninstall" }
function Get-MachineEntry { Get-Entry "HKLM:\$uninstall", "HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" }
function Get-Autostart { (Get-Item $run -ErrorAction SilentlyContinue | ForEach-Object { $_.GetValue('Luna') }) }

# Everything below changes the real profile, so refuse before touching anything.
$reasons = @(
    if ($env:CI -ne 'true' -and !$OnThisPc) { 'this is not CI; pass -OnThisPc to change this user profile' }
    if (Test-Path $dir) { "$dir exists" }
    if (@(Get-UserEntry).Count -or @(Get-MachineEntry).Count) { 'an uninstall entry for Luna exists' }
    if (Get-Process Luna -ErrorAction SilentlyContinue) { 'a Luna process is running' }
    if (Test-Path $data) { "$data exists" }
    if ($null -ne (Get-Autostart)) { 'a Run value "Luna" exists' }
    # Not ours, so the cleanup must never get the chance to delete them.
    if (Test-Path $menu) { "$menu exists" }
    if (Test-Path $desktop) { "$desktop exists" }
)
if ($reasons) {
    $reasons | ForEach-Object { Write-Host "REFUSED: $_" }
    exit 2
}

$repo = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
if (!$Setup) { $Setup = Join-Path $repo 'artifacts/LunaSetup.exe' }
if (!$Zip) { $Zip = Join-Path $repo "artifacts/Luna-$version-win-x64.zip" }
$Setup = (Resolve-Path -LiteralPath $Setup).ProviderPath
$Zip = (Resolve-Path -LiteralPath $Zip).ProviderPath
if ($Previous) { $Previous = (Resolve-Path -LiteralPath $Previous).ProviderPath }

$script:failed = 0
$script:step = 0
$temp = Join-Path ([IO.Path]::GetTempPath()) "LunaSetupTest-$([Guid]::NewGuid().ToString('N'))"

function Check([string]$name, [scriptblock]$test) {
    $why = ''
    try { $ok = [bool](& $test) } catch { $ok = $false; $why = " ($($_.Exception.Message))" }
    if ($ok) { Write-Host "PASS  $name" } else { Write-Host "FAIL  $name$why"; $script:failed++ }
}
function Wait-Until([scriptblock]$condition, [int]$seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!(& $condition)) {
        if ($watch.Elapsed.TotalSeconds -ge $seconds) { return $false }
        Start-Sleep -Milliseconds 200
    }
    $true
}
function Invoke-Limited([string]$file, [string[]]$arguments, [int]$seconds, [string]$cwd = $temp) {
    $process = Start-Process $file -ArgumentList $arguments -WorkingDirectory $cwd -PassThru
    $null = $process.Handle # Windows PowerShell loses ExitCode without it.
    if (!$process.WaitForExit($seconds * 1000)) {
        taskkill /T /F /PID $process.Id | Out-Null
        throw "$(Split-Path $file -Leaf) did not end within $seconds s"
    }
    $process.ExitCode
}
function Install([string]$name, [string[]]$extra, [string]$file = $Setup) {
    $script:step++
    $script:log = Join-Path $temp "$($script:step).log"
    $code = Invoke-Limited $file (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$($script:log)`"") + $extra) 90
    Check "$name`: setup exit code $code" { $code -eq 0 }
    if ($code -ne 0) {
        Get-Content $script:log -Tail 15 -ErrorAction SilentlyContinue | Write-Host
        throw 'setup failed, the remaining checks were skipped'
    }
}
function Uninstall([string]$gone = $dir) {
    $command = @(Get-UserEntry)[0].GetValue('QuietUninstallString')
    if ($command -notmatch '^"([^"]+\\unins\d+\.exe)"\s*(.*)$') { throw "unexpected QuietUninstallString: $command" }
    $file = $Matches[1]
    $arguments = @($Matches[2], '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') | Where-Object { $_ }
    $code = Invoke-Limited $file $arguments 60
    # The uninstaller hands over to a copy of itself, which may finish a moment later.
    $null = Wait-Until { !(Test-Path $gone) -and !@(Get-UserEntry).Count } 30
    $code
}
# Returns once this copy has written its own start line to the shared log.
function Start-Tray([string]$path) {
    function Get-Starts { @(Select-String -LiteralPath "$data\Desktop\events.log" -SimpleMatch 'StartSimulator').Count }
    $before = Get-Starts
    $process = Start-Process $path -ArgumentList '--simulator', '--tray' -WorkingDirectory $temp -PassThru
    if (!(Wait-Until { (Get-Starts) -gt $before } 20)) { Write-Host "Luna in the tray did not log its start: $path" }
    Start-Sleep -Seconds 3 # The log line comes before the tray icon and the window handle.
    $process
}
function Get-Hash([IO.Stream]$stream) {
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Dispose() }
}
function Test-Files {
    $expected = @{}
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        foreach ($entry in $archive.Entries) {
            $path = $entry.FullName.Replace('\', '/')
            if ($path.EndsWith('/')) { continue }
            if (!$path.StartsWith('Luna/')) { throw "ZIP entry outside Luna/: $path" }
            $expected[$path.Substring(5)] = Get-Hash $entry.Open()
        }
    }
    finally { $archive.Dispose() }
    $actual = @{}
    foreach ($file in Get-ChildItem $dir -Recurse -File -Force) {
        $path = $file.FullName.Substring($dir.Length + 1).Replace('\', '/')
        if ($path -notmatch '^unins\d{3}\.(exe|dat|msg)$') { $actual[$path] = Get-Hash ([IO.File]::OpenRead($file.FullName)) }
    }
    $wrong = @(@($expected.Keys) + @($actual.Keys) | Sort-Object -Unique | Where-Object { $expected[$_] -ne $actual[$_] })
    if ($wrong) { throw "$($wrong.Count) differ: $(($wrong | Select-Object -First 5) -join ', ')" }
    $expected.Count -gt 0
}
function Test-Shortcut([string]$path) {
    $target = (New-Object -ComObject WScript.Shell).CreateShortcut($path).TargetPath
    (Test-Path $path) -and $target -eq $exe
}
function Test-Installed([string]$name, [string]$language) {
    Check "$name`: per-user install mode" {
        (Select-String -LiteralPath $script:log -SimpleMatch 'Administrative install mode: No' -Quiet) -and
        (Select-String -LiteralPath $script:log -SimpleMatch 'Install mode root key: HKEY_CURRENT_USER' -Quiet)
    }
    Check "$name`: nothing installed for all users" {
        !@(Get-MachineEntry).Count -and !(Test-Path (Join-Path $env:ProgramFiles 'Luna')) -and
        !(Test-Path (Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Luna.lnk')) -and
        !(Test-Path (Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'Luna.lnk'))
    }
    Check "$name`: files equal the ZIP" { Test-Files }
    Check "$name`: Start menu shortcut" { Test-Shortcut $menu }
    Check "$name`: one uninstall entry, Luna $version" {
        $entries = @(Get-UserEntry)
        $entries.Count -eq 1 -and $entries[0].GetValue('DisplayName') -ceq 'Luna' -and
        $entries[0].GetValue('DisplayVersion') -eq $version -and $entries[0].GetValue('QuietUninstallString')
    }
    Check "$name`: setup language $language" { @(Get-UserEntry)[0].GetValue('Inno Setup: Language') -eq $language }
}
function Get-Settings {
    ($(foreach ($file in 'luna.json', 'events.log') { [Convert]::ToBase64String([IO.File]::ReadAllBytes("$data\Desktop\$file")) })) -join '|'
}
function Test-Removed([string]$name) {
    Check "$name`: program folder removed" { !(Test-Path $dir) }
    Check "$name`: shortcuts removed" { !(Test-Path $menu) -and !(Test-Path $desktop) }
    Check "$name`: uninstall entry removed" { !@(Get-UserEntry).Count }
}

$own = "`"$exe`" --tray"
# A neighbor with the same prefix catches a careless "starts with the program folder" test.
$foreign = "`"$dir-portable\Luna.exe`" --tray"
$custom = Join-Path $temp 'custom'
$other = $null
try {
    New-Item $temp -ItemType Directory | Out-Null
    New-Item "$data\Desktop" -ItemType Directory | Out-Null
    [IO.File]::WriteAllText("$data\Desktop\luna.json",
        '{"Settings":{"Language":"ru","Theme":0,"CloseToTray":true,"Diagnostics":false,"LowBattery":true,"Transparency":37},"Profiles":[],"Window":null,"Schema":3,"Curves":[]}')
    [IO.File]::WriteAllText("$data\Desktop\events.log", "setup test marker`n")
    $settings = Get-Settings

    $system = (Get-UICulture).TwoLetterISOLanguageName
    if ($system -notin 'ru', 'zh') { $system = 'en' }
    Install 'fresh' @()
    Test-Installed 'fresh' $system
    Check 'fresh: no desktop shortcut by default' { !(Test-Path $desktop) }
    Check 'fresh: no autostart by default' { $null -eq (Get-Autostart) }
    Check 'fresh: settings untouched' { (Get-Settings) -ceq $settings }

    Check 'installed app runs and ends by itself' {
        $code = Invoke-Limited $exe '--smoke', '--simulator' 60
        if (Test-Path "$temp\LunaProbe\failure.txt") { throw (Get-Content "$temp\LunaProbe\failure.txt" -TotalCount 1) }
        $code -eq 0 -and (Test-Path "$temp\LunaProbe\report.txt")
    }

    [IO.File]::WriteAllText("$dir\Luna.Stale.dll", 'old')
    Install 'update' '/LANG=en', '/TASKS="desktopicon"'
    Test-Installed 'update' 'en'
    Check 'update: stale DLL removed' { !(Test-Path "$dir\Luna.Stale.dll") }
    Check 'update: desktop shortcut with the task' { Test-Shortcut $desktop }
    Check 'update: settings byte for byte' { (Get-Settings) -ceq $settings }

    [IO.File]::WriteAllText("$dir\Luna.Stale.dll", 'old')
    $app = Start-Tray $exe
    Check 'running update: Luna is in the tray' { !$app.HasExited }
    Install 'running update' '/LANG=ru'
    Check 'running update: Luna was closed' { $app.WaitForExit(10000) }
    Test-Installed 'running update' 'ru'
    Check 'running update: stale DLL removed' { !(Test-Path "$dir\Luna.Stale.dll") }
    # Luna itself saves on the way out, so compare a value here and not the bytes.
    Check 'running update: settings kept' {
        (Get-Content "$data\Desktop\luna.json" -Raw | ConvertFrom-Json).Settings.Transparency -eq 37
    }
    if (!$app.HasExited) { $app.Kill(); $null = $app.WaitForExit(10000) }

    # A fresh Windows runner may not have a per-user Run key yet.
    # Open or create the key without replacing any existing startup entries.
    $startupKey = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($run.Substring(6))
    $startupKey.Dispose()
    New-ItemProperty $run -Name Luna -Value $own -PropertyType String -Force | Out-Null
    $settings = Get-Settings
    $code = Uninstall
    Check "uninstall: exit code $code" { $code -eq 0 }
    Test-Removed 'uninstall'
    Check 'uninstall: own autostart removed' { $null -eq (Get-Autostart) }
    Check 'uninstall: settings kept' { (Get-Settings) -ceq $settings }

    Install 'reinstall' '/LANG=zh'
    Test-Installed 'reinstall' 'zh'
    Check 'reinstall: no desktop shortcut by default' { !(Test-Path $desktop) }
    New-ItemProperty $run -Name Luna -Value $foreign -PropertyType String -Force | Out-Null
    $code = Uninstall
    Check "uninstall beside another copy: exit code $code" { $code -eq 0 }
    Test-Removed 'uninstall beside another copy'
    Check 'uninstall beside another copy: foreign autostart kept' { (Get-Autostart) -ceq $foreign }
    Check 'uninstall beside another copy: settings kept' { (Get-Settings) -ceq $settings }
    Remove-ItemProperty $run -Name Luna

    [IO.Compression.ZipFile]::ExtractToDirectory($Zip, "$temp\other")
    $other = Start-Tray "$temp\other\Luna\Luna.exe"
    Check 'other copy running: it is in the tray' { !$other.HasExited }
    $code = Invoke-Limited $Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$temp\blocked.log`"" 60
    Check "other copy running: setup refuses, exit code $code" { $code -ne 0 }
    Check 'other copy running: nothing installed' { !(Test-Path $exe) -and !(Test-Path $menu) -and !@(Get-UserEntry).Count }
    Check 'other copy running: it keeps running' { !$other.HasExited }
    if (!$other.HasExited) { $other.Kill(); $null = $other.WaitForExit(10000) }
    # The other copy writes to the real settings folder too, so compare a value and not the bytes.
    Check 'other copy running: settings kept' {
        (Get-Content "$data\Desktop\luna.json" -Raw | ConvertFrom-Json).Settings.Transparency -eq 37
    }
    if (@(Get-UserEntry).Count) { $null = Uninstall }

    New-Item $custom -ItemType Directory | Out-Null
    [IO.File]::WriteAllText("$custom\Other.dll", 'foreign')
    function Test-Foreign { [IO.File]::ReadAllText("$custom\Other.dll") -ceq 'foreign' }
    Install 'foreign folder' "/DIR=`"$custom`""
    Check 'foreign folder: Luna installed there' { (Test-Path "$custom\Luna.exe") -and !(Test-Path $dir) }
    Check 'foreign folder: setup keeps its files' { Test-Foreign }
    $code = Uninstall "$custom\Luna.exe"
    Check "foreign folder: uninstall exit code $code" { $code -eq 0 }
    Check 'foreign folder: uninstall removes Luna' {
        !(Test-Path "$custom\Luna.exe") -and !(Test-Path $menu) -and !@(Get-UserEntry).Count
    }
    Check 'foreign folder: uninstall keeps its files' { Test-Foreign }

    if ($Previous) {
        $file = "$data\Desktop\luna.json"
        Get-ChildItem "$data\Desktop" -Filter 'luna.json*' | Remove-Item -Force
        $bands = (0..9 | ForEach-Object { '{"Shape":2,"Hertz":' + (100 + $_ * 1000) + ',"Quality":1.25,"Gain":' + ($_ - 5) + '}' }) -join ','
        [IO.File]::WriteAllText($file, '{"Settings":{"Language":"ru","Theme":2,"CloseToTray":true,"Diagnostics":false,"LowBattery":false,"Transparency":37},' +
            '"Profiles":[],"Window":null,"Schema":3,"Curves":[{"Id":"7d1c1c5e-4c53-4a4e-8a52-0c1b6c3a1f02","Name":"Bass","Curve":{"Bands":[' + $bands +
            '],"Preamp":-4.5},"ModifiedAt":"2027-01-01T10:00:00+06:00"}]}')
        function Test-Data([int]$schema) {
            $json = Get-Content $file -Raw | ConvertFrom-Json
            $curve = @($json.Curves)
            $json.Schema -eq $schema -and $json.Settings.Transparency -eq 37 -and $json.Settings.Theme -eq 2 -and !$json.Settings.LowBattery -and
            $json.Settings.Language -eq 'ru' -and $curve.Count -eq 1 -and $curve[0].Name -ceq 'Bass' -and $curve[0].Curve.Preamp -eq -4.5 -and
            (@($curve[0].Curve.Bands | ForEach-Object { $_.Gain }) -join ' ') -eq '-5 -4 -3 -2 -1 0 1 2 3 4'
        }

        Install 'older release' '/LANG=ru', '/TASKS="desktopicon"' $Previous
        $old = @(Get-UserEntry)[0].GetValue('DisplayVersion')
        Check "older release: $old is older than $version" { [version]$old -lt [version]$version }
        New-ItemProperty $run -Name Luna -Value $own -PropertyType String -Force | Out-Null
        $app = Start-Tray $exe
        Check "from $old`: it is in the tray" { !$app.HasExited }
        Install "from $old" @()
        Check "from $old`: it was closed" { $app.WaitForExit(10000) }
        if (!$app.HasExited) { $app.Kill(); $null = $app.WaitForExit(10000) }
        Test-Installed "from $old" $system
        Check "from $old`: desktop shortcut kept" { Test-Shortcut $desktop }
        Check "from $old`: autostart kept" { (Get-Autostart) -ceq $own }
        Check "from $old`: settings and curve not touched by setup" { Test-Data 3 }

        $before = [Convert]::ToBase64String([IO.File]::ReadAllBytes($file))
        $app = Start-Tray $exe
        Check "from $old`: the new version runs" { !$app.HasExited }
        # Setup closes Luna, which saves on the way out.
        Install "first run after $old" @()
        Check "first run after $old`: Luna was closed" { $app.WaitForExit(10000) }
        if (!$app.HasExited) { $app.Kill(); $null = $app.WaitForExit(10000) }
        Check "first run after $old`: settings and curve migrated" { Test-Data 4 }
        Check "first run after $old`: the old file is kept byte for byte" { [Convert]::ToBase64String([IO.File]::ReadAllBytes("$file.v3")) -ceq $before }
        $code = Uninstall
        Check "uninstall after $old`: exit code $code" { $code -eq 0 }
        Test-Removed "uninstall after $old"
        Check "uninstall after $old`: own autostart removed" { $null -eq (Get-Autostart) }
        Check "uninstall after $old`: settings and curve kept" { Test-Data 4 }
    }
}
catch {
    Write-Host "FAIL  $($_.Exception.Message)"
    $script:failed++
}
finally {
    # The guard above proved that none of this existed, so whatever is there now came from this run.
    $ErrorActionPreference = 'Continue'
    function Stop-Installed {
        Get-Process Luna -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dir\*" } | Stop-Process -Force
    }
    Stop-Installed
    if ($other -and !$other.HasExited) { $other.Kill(); $null = $other.WaitForExit(10000) }
    if (@(Get-UserEntry).Count) { try { $null = Uninstall } catch { Write-Host "cleanup: $($_.Exception.Message)" } }
    Stop-Installed
    foreach ($entry in @(Get-UserEntry)) { Remove-Item -LiteralPath $entry.PSPath -Recurse -Force }
    if ((Get-Autostart) -in $own, $foreign) { Remove-ItemProperty $run -Name Luna }
    foreach ($path in $dir, $menu, $desktop, $data, $custom, "$temp\other") {
        if (Test-Path $path) { Remove-Item -LiteralPath $path -Recurse -Force }
        if (Test-Path $path) { Write-Host "FAIL  cleanup left $path"; $script:failed++ }
    }
    if ($script:failed) { Write-Host "Logs: $temp" }
    elseif (Test-Path $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
Write-Host "$($script:failed) failed"
exit [int]($script:failed -gt 0)
