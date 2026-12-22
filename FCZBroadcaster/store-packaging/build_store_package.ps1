# Build MSIX package for Microsoft Store submission
# Requires: Visual Studio 2022 with "MSIX Packaging Tools" workload
$ErrorActionPreference = "Stop"

$root = Split-Path $PSScriptRoot -Parent
$wapproj = Join-Path $PSScriptRoot "FCZBroadcaster.Package.wapproj"
$outputDir = Join-Path $PSScriptRoot "output"

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "FCZ Broadcaster - Store MSIX Build" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

# Step 1: Generate logo assets if missing
$imagesDir = Join-Path $PSScriptRoot "Images"
if (-not (Test-Path (Join-Path $imagesDir "StoreLogo.png"))) {
    Write-Host "[1/3] Generating placeholder Store images..." -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot "build_store_assets.ps1")
} else {
    Write-Host "[1/3] Store images found." -ForegroundColor Gray
}

# Step 2: Find MSBuild (Visual Studio)
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = $null
if (Test-Path $vswhere) {
    $vsPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
    if ($vsPath) {
        $candidate = Join-Path $vsPath "MSBuild\Current\Bin\MSBuild.exe"
        if (Test-Path $candidate) { $msbuild = $candidate }
    }
}
if (-not $msbuild) {
    $msbuild = "msbuild"
}

Write-Host "[2/3] Building MSIX via MSBuild..." -ForegroundColor Yellow
Write-Host "  MSBuild: $msbuild" -ForegroundColor Gray

if (-not (Test-Path $wapproj)) {
    Write-Host "Packaging project not found: $wapproj" -ForegroundColor Red
    exit 1
}

& $msbuild $wapproj `
    /p:Configuration=Release `
    /p:Platform=x64 `
    /p:AppxPackageDir="$outputDir\" `
    /p:UapAppxPackageBuildMode=StoreUpload `
    /p:AppxBundle=Always `
    /p:AppxBundlePlatforms=x64

if ($LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "MSBuild failed. Install Visual Studio 2022 with:" -ForegroundColor Red
    Write-Host "  - .NET desktop development" -ForegroundColor Yellow
    Write-Host "  - MSIX Packaging Tools (or Windows application packaging)" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "Alternative: Open FCZBroadcaster.sln in Visual Studio," -ForegroundColor Cyan
    Write-Host "  right-click FCZBroadcaster.Package -> Publish -> Create App Packages -> Microsoft Store" -ForegroundColor Cyan
    exit 1
}

Write-Host "[3/3] Done." -ForegroundColor Green
$upload = Get-ChildItem -Path $outputDir -Recurse -Filter "*.msixupload" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($upload) {
    Write-Host "Upload this file to Partner Center:" -ForegroundColor Green
    Write-Host "  $($upload.FullName)" -ForegroundColor White
} else {
    $msix = Get-ChildItem -Path $outputDir -Recurse -Filter "*.msix*" -ErrorAction SilentlyContinue | Select-Object -First 3
    if ($msix) {
        Write-Host "Packages created:" -ForegroundColor Green
        $msix | ForEach-Object { Write-Host "  $($_.FullName)" }
    }
}

Write-Host "========================================" -ForegroundColor Cyan
