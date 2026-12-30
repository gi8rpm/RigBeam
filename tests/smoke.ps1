# Installs the built RigBeam on this PC, starts it with a dummy radio and the simulated antenna, then removes it.
# Meant for the GitHub build: it overwrites RigBeam's settings.
param([string]$Version)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This replaces your RigBeam settings. It is only for the GitHub build.' }
$out = Join-Path $PWD 'build\smoke'; New-Item -ItemType Directory -Force $out | Out-Null
$dir = "$env:LOCALAPPDATA\Programs\RigBeam"; $data = "$env:APPDATA\RigBeam"

$p = Start-Process build\RigBeam-Setup.exe '/S' -PassThru -Wait
if ($p.ExitCode -ne 0) { throw "Setup ended with code $($p.ExitCode)" }
New-Item -ItemType Directory -Force $data | Out-Null
@'
<?xml version="1.0"?>
<AppConfig><RcuPort>SIMULATOR</RcuPort><AutoUpdate>false</AutoUpdate><ActiveRadioId>a</ActiveRadioId><Radios>
<RadioConfig><Id>a</Id><Name>Dummy</Name><ModelId>1</ModelId><ModelName>Hamlib Dummy</ModelName><TcpPort>4532</TcpPort></RadioConfig>
<RadioConfig><Id>b</Id><Name>Not plugged in</Name><ModelId>3073</ModelId><ModelName>Icom IC-7300</ModelName><Port>COM77</Port><TcpPort>4534</TcpPort></RadioConfig>
</Radios></AppConfig>
'@ | Set-Content "$data\settings.xml" -Encoding UTF8

$app = Start-Process "$dir\RigBeam.exe" -PassThru
Start-Sleep 15
try {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $b = New-Object Drawing.Bitmap $s.Width, $s.Height
    [Drawing.Graphics]::FromImage($b).CopyFromScreen(0, 0, 0, 0, $b.Size)
    $b.Save("$out\screen.png")
} catch { Write-Host "No screenshot: $_" }
$alive = -not $app.HasExited
if ($alive) { $app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(15000)) { $app.Kill(); throw 'RigBeam did not close' } }
$log = Get-Content "$data\log.txt" -Raw
Copy-Item "$data\log.txt" $out
Write-Host $log
if (-not $alive) { throw 'RigBeam stopped by itself' }
foreach ($want in "RigBeam $Version started", 'RCU-06 connected on SIMULATOR', 'Dummy: connected', 'COM77 was not found', 'RigBeam closed') {
    if (-not $log.Contains($want)) { throw "Missing from the log: $want" }
}
if ($log -match 'Fatal|Error:') { throw 'The log has errors' }
if (Get-Process rigctld -ErrorAction SilentlyContinue) { throw 'Hamlib was left running' }

Start-Process "$dir\Uninstall.exe" '/S' -Wait
for ($i = 0; $i -lt 40 -and (Test-Path $dir); $i++) { Start-Sleep -Milliseconds 500 }
if (Test-Path $dir) { throw 'Uninstall left files behind' }
Remove-Item -Recurse -Force $data
Write-Host 'Smoke test passed'
