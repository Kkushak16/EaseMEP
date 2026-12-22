<#
  In-Revit integration test for EaseMEP.

  Builds tests/SmartMepRouter.RevitSelfTest, copies a sample model (and its linked models) to a temp folder,
  installs a temporary add-in manifest, starts Revit with EASEMEP_SELFTEST_* set, waits for the log, then
  removes the manifest. The sample model is never saved.

  Revit asks whether to load the unsigned test add-in (and EaseMEP, unless you chose "Always Load" before):
  click "Load Once" (or "Always Load") when the prompt appears. The script does not change trust settings.

  Usage:  powershell -ExecutionPolicy Bypass -File scripts\revit-selftest.ps1 [-RevitDir "D:\Apps\Revit 2027"] [-TimeoutMinutes 15] [-CaptureDir C:\out]
#>
param(
    [string]$RevitDir = "D:\Apps\Revit 2027",
    [string]$Year = "2027",
    [string]$Model = "Snowdon Towers Sample HVAC.rvt",
    [string[]]$Links = @("Snowdon Towers Sample Architectural.rvt", "Snowdon Towers Sample Structural.rvt"),
    [string]$Dotnet = "D:\dotnet\dotnet.exe",
    [int]$TimeoutMinutes = 15,
    # Demo stills instead of tests: Revit's own ExportImage of a real re-route, written to this folder.
    [string]$CaptureDir = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$manifest = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Year\EaseMEP.SelfTest.addin"

if (Get-Process Revit -ErrorAction SilentlyContinue) { throw "Revit is running. Close it first." }

& $Dotnet build (Join-Path $root "SmartMepRouter.sln") -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Solution build failed" }
& $Dotnet build (Join-Path $root "tests\SmartMepRouter.RevitSelfTest\SmartMepRouter.RevitSelfTest.csproj") -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Self-test build failed" }
$dll = Join-Path $root "tests\SmartMepRouter.RevitSelfTest\bin\Debug\net8.0-windows\SmartMepRouter.RevitSelfTest.dll"

$work = Join-Path $env:TEMP "easemep-selftest"
New-Item -ItemType Directory -Force $work | Out-Null
foreach ($f in @($Model) + $Links) {
    $src = Join-Path $RevitDir "Samples\$f"
    $dst = Join-Path $work $f
    if ((Test-Path $src) -and -not (Test-Path $dst)) { Copy-Item $src $dst }
}
$log = Join-Path $work "selftest.log"
Remove-Item $log -ErrorAction SilentlyContinue

try {
    (Get-Content (Join-Path $root "tests\SmartMepRouter.RevitSelfTest\EaseMEP.SelfTest.addin.template") -Raw).Replace("__DLL__", $dll) |
        Set-Content -Encoding UTF8 $manifest

    $env:EASEMEP_SELFTEST_OUT = $log
    $env:EASEMEP_SELFTEST_MODEL = Join-Path $work $Model
    if ($CaptureDir) { New-Item -ItemType Directory -Force $CaptureDir | Out-Null; $env:EASEMEP_CAPTURE_DIR = $CaptureDir }
    $p = Start-Process (Join-Path $RevitDir "Revit.exe") -ArgumentList "/nosplash" -PassThru

    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    while ((Get-Date) -lt $deadline -and -not $p.HasExited) {
        if ((Test-Path $log) -and (Select-String -Path $log -Pattern "^DONE" -Quiet)) { break }
        Start-Sleep -Seconds 5
    }
    if (-not $p.HasExited) {
        if (-not $p.WaitForExit(60000)) { Stop-Process -Id $p.Id -Force }
    }
}
finally {
    Remove-Item $manifest -ErrorAction SilentlyContinue
    Remove-Item Env:\EASEMEP_SELFTEST_OUT, Env:\EASEMEP_SELFTEST_MODEL, Env:\EASEMEP_CAPTURE_DIR -ErrorAction SilentlyContinue
}

if (-not (Test-Path $log)) { Write-Host "No log written - Revit did not reach the test (add-in security prompt answered Do Not Load, or sign-in/licence dialog)."; exit 2 }
Get-Content $log
if (Select-String -Path $log -Pattern "^FAIL" -Quiet) { exit 1 }
if (-not (Select-String -Path $log -Pattern "^DONE" -Quiet)) { Write-Host "Timed out."; exit 3 }
exit 0
