param(
    [switch]$Tests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw "The .NET Framework 4.8 C# compiler was not found at $csc"
}

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null

$src = Join-Path $root 'src'
$common = @(
    'NativeMethods.cs',
    'ProcessFinder.cs',
    'RemoteMemory.cs',
    'PeImportResolver.cs',
    'HookLayout.cs',
    'TimingBoost.cs',
    'StubBytes.cs'
) | ForEach-Object { Join-Path $src $_ }

$appFiles = @($common) + @(
    (Join-Path $src 'MainForm.cs'),
    (Join-Path $src 'Program.cs'),
    (Join-Path $src 'AssemblyInfo.cs')
)
$appOut = Join-Path $dist 'PukeySpeed.exe'
# csc truncates an existing output in place, preserving the old file's
# security descriptor. A descriptor carrying an NTFS mandatory integrity
# label (e.g. Medium, from a file once created by a medium-IL process)
# pins every rebuilt exe to that level and blocks opening a
# higher-integrity game. Always start from a fresh file.
Remove-Item $appOut -Force -ErrorAction SilentlyContinue
$manifest = Join-Path $src 'app.manifest'
$icon = Join-Path $src 'PukeySpeed.ico'
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:4',
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    "/win32manifest:$manifest", "/win32icon:$icon", "/out:$appOut"
) + $appFiles
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Application build failed."
}
Write-Host "Built $appOut ($((Get-Item $appOut).Length) bytes)"

if ($Tests) {
    $bin = Join-Path $root 'tests\bin'
    New-Item -ItemType Directory -Force -Path $bin | Out-Null
    $harnessFiles = @($common) + @((Join-Path $root 'tests\TestHarness.cs'))
    $harnessOut = Join-Path $bin 'TestHarness.exe'
    $testArgs = @(
        '/nologo', '/target:exe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:4',
        '/r:System.dll', '/r:System.Core.dll', '/main:PukeySpeedTests.TestHarness',
        "/out:$harnessOut"
    ) + $harnessFiles
    & $csc @testArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Test harness build failed."
    }
    Write-Host "Built $harnessOut"

    $targetSource = Join-Path $root 'tests\QpcTarget.c'
    $targetOut = Join-Path $bin 'QpcTarget.exe'
    $tcc = Join-Path $root 'tools\tcc\tcc\tcc.exe'
    if (Test-Path $tcc) {
        if (Test-Path $targetOut) {
            Remove-Item $targetOut -Force
        }
        & $tcc -o $targetOut $targetSource
        if ($LASTEXITCODE -ne 0) {
            throw "Native test target build failed."
        }
        Write-Host "Built $targetOut"

        $dummyDir = Join-Path $bin 'GameDummy'
        New-Item -ItemType Directory -Force -Path $dummyDir | Out-Null
        $dummyOut = Join-Path $dummyDir 'PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe'
        if (Test-Path $dummyOut) {
            Remove-Item $dummyOut -Force
        }
        & $tcc -o $dummyOut $targetSource
        if ($LASTEXITCODE -ne 0) {
            throw "Dummy game build failed."
        }
        Write-Host "Built $dummyOut"
    } else {
        Write-Warning "TCC was not found; tests\bin\QpcTarget.exe must already exist to run the tests."
    }

    $uiFiles = @($common) + @(
        (Join-Path $src 'MainForm.cs'),
        (Join-Path $root 'tests\UiFlowTest.cs')
    )
    $uiOut = Join-Path $bin 'UiFlowTest.exe'
    $uiArgs = @(
        '/nologo', '/target:exe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:4',
        '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
        "/win32manifest:$manifest", "/win32icon:$icon",
        '/main:PukeySpeedTests.UiFlowTest', "/out:$uiOut"
    ) + $uiFiles
    & $csc @uiArgs
    if ($LASTEXITCODE -ne 0) {
        throw "UI flow test build failed."
    }
    Write-Host "Built $uiOut"

    $probeFiles = @($common) + @((Join-Path $root 'tests\RealGameProbe.cs'))
    $probeOut = Join-Path $bin 'RealGameProbe.exe'
    $probeArgs = @(
        '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:4',
        '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
        "/win32manifest:$manifest",
        '/main:PukeySpeedTests.RealGameProbe', "/out:$probeOut"
    ) + $probeFiles
    & $csc @probeArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Real game probe build failed."
    }
    Write-Host "Built $probeOut"
}
