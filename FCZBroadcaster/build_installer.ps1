# FCZ Broadcaster - Optimized build & installer script
# Version 3.1.2

$ErrorActionPreference = "Stop"
$publishDir = Join-Path $PSScriptRoot "publish_installer"

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "FCZ Broadcaster v3.1.2 - Optimized Build" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

Write-Host "[1/6] Stopping FCZ Broadcaster..." -ForegroundColor Yellow
Stop-Process -Name "FCZBroadcaster" -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

Write-Host "[2/6] Cleaning publish folder..." -ForegroundColor Yellow
if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

Write-Host "[3/6] Publishing (optimized, self-contained x64)..." -ForegroundColor Yellow
dotnet publish "$PSScriptRoot\FCZBroadcaster.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    /p:PublishSingleFile=false `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    Write-Host "Publish failed." -ForegroundColor Red
    exit 1
}

Write-Host "[4/6] Stripping non-essential publish files..." -ForegroundColor Yellow
Get-ChildItem -Path $publishDir -Recurse -Include *.pdb,*.xml -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notlike "FCZBroadcaster.deps.json" } |
    Remove-Item -Force -ErrorAction SilentlyContinue

# Remove non-English language folders (WPF/.NET satellite assemblies)
Get-ChildItem -Path $publishDir -Directory -ErrorAction SilentlyContinue |
    Where-Object {
        $_.Name -ne 'runtimes' -and $_.Name -ne 'Resources' -and $_.Name -ne 'en' -and
        $_.Name -match '^[a-z]{2}(-[A-Za-z]{2,8})?$'
    } |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

$publishSizeMb = [math]::Round((Get-ChildItem $publishDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB, 2)
Write-Host "  Publish folder: $publishSizeMb MB" -ForegroundColor Gray

Write-Host "[5/6] Building installer (Inno Setup)..." -ForegroundColor Yellow
$innoSetupCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$innoSetupPath = $innoSetupCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $innoSetupPath) {
    Write-Host "Inno Setup not found. Install with: winget install JRSoftware.InnoSetup" -ForegroundColor Red
    exit 1
}

& $innoSetupPath "$PSScriptRoot\FCZBroadcaster_Setup.iss"
if ($LASTEXITCODE -ne 0) {
    Write-Host "Installer build failed." -ForegroundColor Red
    exit 1
}

Write-Host "[6/6] Done." -ForegroundColor Yellow
$installerPath = Join-Path $PSScriptRoot "installer_output\FCZBroadcaster_v3.1.2_Setup.exe"
if (Test-Path $installerPath) {
    $installer = Get-Item $installerPath
    $sizeMb = [math]::Round($installer.Length / 1MB, 2)
    Write-Host "Installer: $($installer.FullName)" -ForegroundColor Green
    Write-Host "Size: $sizeMb MB" -ForegroundColor Green
} else {
    Write-Host "Installer not found at $installerPath" -ForegroundColor Red
    exit 1
}

Write-Host "========================================" -ForegroundColor Cyan
