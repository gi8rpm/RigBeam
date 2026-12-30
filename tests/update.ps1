# After a release: installs a copy of RigBeam marked as an old version and checks that it updates itself from GitHub.
# If this fails, installed copies may not be able to update, so fix it before doing anything else.
param([string]$Version)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This replaces your RigBeam settings. It is only for the GitHub build.' }
$old = '1.0.1'
$dir = "$env:LOCALAPPDATA\Programs\RigBeam"; $data = "$env:APPDATA\RigBeam"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RigBeam'
function Wait-For([string]$what, [int]$seconds, [scriptblock]$test) {
    for ($i = 0; $i -lt $seconds; $i++) { if (& $test) { Write-Host "OK: $what"; return }; Start-Sleep 1 }
    if (Test-Path "$data\log.txt") { Get-Content "$data\log.txt" | Write-Host }
    throw "Did not happen: $what"
}

(Get-Content src/Version.cs -Raw) -replace '"\d+\.\d+\.\d+"', "`"$old`"" | Set-Content src/Version.cs
cmd /c build.bat; if ($LASTEXITCODE) { throw 'Build failed' }
& "${env:ProgramFiles(x86)}\NSIS\makensis.exe" /V2 "/DVERSION=$old" installer\RigBeam.nsi; if ($LASTEXITCODE) { throw 'Installer failed' }
Start-Process build\RigBeam-Setup.exe '/S' -Wait
New-Item -ItemType Directory -Force $data | Out-Null
'<?xml version="1.0"?><AppConfig><RcuPort>SIMULATOR</RcuPort></AppConfig>' | Set-Content "$data\settings.xml" -Encoding UTF8

$app = Start-Process "$dir\RigBeam.exe" -PassThru
Wait-For "$old downloads $Version from GitHub" 120 { (Test-Path "$data\log.txt") -and (Select-String -Quiet -SimpleMatch "Update $Version downloaded" "$data\log.txt") }
$app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(15000)) { throw 'RigBeam did not close' }
Start-Process "$dir\RigBeam.exe"
Wait-For "$Version is installed and running" 90 {
    (Get-ItemProperty $key).DisplayVersion -eq $Version -and (Select-String -Quiet -SimpleMatch "RigBeam $Version started" "$data\log.txt") -and (Get-Process RigBeam -ErrorAction SilentlyContinue)
}
Get-Content "$data\log.txt" | Write-Host
Get-Process RigBeam | Stop-Process
