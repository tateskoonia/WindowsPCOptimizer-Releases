<#
.SYNOPSIS
    Builds Windows PC Optimizer: frontend, tests (optional), self-contained publish and optionally an Inno Setup installer.

.PARAMETER SkipFrontend
    Do not rebuild the React frontend (uses the existing wwwroot output).

.PARAMETER SkipTests
    Do not run the xUnit test suite.

.PARAMETER NoInstaller
    Only publish the application; skip the Inno Setup step.

.PARAMETER Version
    Version stamped into the installer name (default: 1.0.0).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
#>
[CmdletBinding()]
param(
    [switch]$SkipFrontend,
    [switch]$SkipTests,
    [switch]$NoInstaller,
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $root 'src\WindowsPCOptimizer.App\WindowsPCOptimizer.App.csproj'
$testProject = Join-Path $root 'tests\WindowsPCOptimizer.Tests\WindowsPCOptimizer.Tests.csproj'
$frontendDir = Join-Path $root 'frontend'
$publishDir = Join-Path $root 'artifacts\publish\win-x64'
$wwwrootIndex = Join-Path $root 'src\WindowsPCOptimizer.App\wwwroot\index.html'
$issFile = Join-Path $root 'installer\WindowsPCOptimizer.iss'
$installerDir = Join-Path $root 'artifacts\installer'

function Step([string]$title) { Write-Host "`n=== $title ===" -ForegroundColor Cyan }
function Fail([string]$message) { Write-Host "ERROR: $message" -ForegroundColor Red; exit 1 }

# 1. Frontend -----------------------------------------------------------------
if (-not $SkipFrontend) {
    Step 'Frontend (npm run build)'
    Push-Location $frontendDir
    try {
        if (-not (Test-Path (Join-Path $frontendDir 'node_modules'))) {
            Write-Host 'node_modules missing - running npm ci...'
            npm ci
            if ($LASTEXITCODE -ne 0) { Fail 'npm ci failed.' }
        }
        npm run build
        if ($LASTEXITCODE -ne 0) { Fail 'Frontend build failed.' }
    }
    finally { Pop-Location }
}

if (-not (Test-Path $wwwrootIndex)) {
    Fail "Frontend output not found at $wwwrootIndex. Run without -SkipFrontend or build the frontend first (cd frontend; npm install; npm run build)."
}

# 2. Tests --------------------------------------------------------------------
if (-not $SkipTests) {
    Step 'Tests (dotnet test)'
    dotnet test $testProject -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Fail 'Tests failed - aborting the release build.' }
}

# 3. Publish ------------------------------------------------------------------
Step "Publish self-contained win-x64 -> $publishDir"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $appProject -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:InformationalVersion=$Version `
    -p:DebugType=none -p:DebugSymbols=false `
    -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { Fail 'dotnet publish failed.' }

$exe = Join-Path $publishDir 'WindowsPCOptimizer.exe'
if (-not (Test-Path $exe)) { Fail "Published executable not found: $exe" }
$size = [math]::Round(((Get-ChildItem $publishDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host "Published files: $size MB at $publishDir"

# 4. Installer (optional) -----------------------------------------------------
if ($NoInstaller) {
    Write-Host "`nInstaller step skipped (-NoInstaller)." -ForegroundColor Yellow
    exit 0
}

Step 'Installer (Inno Setup)'
$iscc = $null
$cmd = Get-Command iscc -ErrorAction SilentlyContinue
if ($cmd) { $iscc = $cmd.Source }
if (-not $iscc) {
    foreach ($candidate in @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe")) {
        if ($candidate -and (Test-Path $candidate)) { $iscc = $candidate; break }
    }
}

if (-not $iscc) {
    Write-Host 'Inno Setup 6 (ISCC.exe) was not found on this machine.' -ForegroundColor Yellow
    Write-Host 'The application is published and ready to run from:' -ForegroundColor Yellow
    Write-Host "  $publishDir" -ForegroundColor Yellow
    Write-Host 'To build the installer, install Inno Setup 6 from https://jrsoftware.org/isdl.php and run:' -ForegroundColor Yellow
    Write-Host "  iscc /DAppVersion=$Version /DPublishDir=$publishDir `"$issFile`"" -ForegroundColor Yellow
    exit 0
}

New-Item -ItemType Directory -Force -Path $installerDir | Out-Null
& $iscc "/DAppVersion=$Version" "/DPublishDir=$publishDir" $issFile
if ($LASTEXITCODE -ne 0) { Fail 'ISCC failed.' }

$setup = Get-ChildItem $installerDir -Filter "WindowsPCOptimizer-Setup-$Version*.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($setup) { Write-Host "`nInstaller: $($setup.FullName) ($([math]::Round($setup.Length / 1MB, 1)) MB)" -ForegroundColor Green }
