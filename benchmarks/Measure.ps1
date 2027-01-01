#requires -Version 7.0
param([ValidateRange(1,30)][int]$Count = 3, [switch]$Simulator, [switch]$Absent)
$ErrorActionPreference = 'Stop'
if ($Absent -and !$Simulator) { throw 'Absent requires Simulator' }
$exe = Resolve-Path "$PSScriptRoot/../src/Luna.App/bin/Release/net11.0-windows/Luna.exe"
$options = @('--measure')
if ($Simulator) { $options += '--simulator' }
if ($Absent) { $options += '--absent' }
for ($i=1; $i -le $Count; $i++) {
    $folder = New-Item -ItemType Directory -Path "$PSScriptRoot/../artifacts/measurement-$([Guid]::NewGuid())"
    $proc = Start-Process -FilePath $exe.Path -ArgumentList $options -WorkingDirectory $folder.FullName -WindowStyle Hidden -PassThru
    if (!$proc.WaitForExit(65000) -or $proc.ExitCode -ne 0) { throw "Probe failed, see $folder" }
    Get-Content "$folder/LunaProbe/report.txt"
}
