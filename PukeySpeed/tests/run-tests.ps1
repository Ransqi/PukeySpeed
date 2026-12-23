$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$gameProcessName = 'PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping'
if (Get-Process -Name $gameProcessName -ErrorAction SilentlyContinue) {
    throw "The real game is running. Close it before running the automated tests."
}

& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\build.ps1') -Tests
if ($LASTEXITCODE -ne 0) {
    throw "Test build failed."
}

& (Join-Path $root 'tests\bin\TestHarness.exe') run
if ($LASTEXITCODE -ne 0) {
    throw "Hook tests failed."
}

& (Join-Path $root 'tests\bin\UiFlowTest.exe')
if ($LASTEXITCODE -ne 0) {
    throw "UI flow tests failed."
}
