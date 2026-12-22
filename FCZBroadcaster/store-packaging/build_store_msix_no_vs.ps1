# Build Microsoft Store MSIX - NO Visual Studio required
# Uses: dotnet SDK (already installed) + small SDK BuildTools NuGet download (~200 MB cache)
param(
    [string]$Configuration = "Release",
    [string]$Version = "3.1.2.0"
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$projectRoot = Split-Path $here -Parent
$publishDir = Join-Path $here "publish_msix"
$stageDir = Join-Path $here "msix_staging"
$outputDir = Join-Path $here "output"
$manifestSrc = Join-Path $here "Package.appxmanifest"
$identityFile = Join-Path $here "partner-identity.json"

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "FCZ Broadcaster - MSIX (No Visual Studio)" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

# Optional: merge Partner Center identity after you reserve the app name
if (Test-Path $identityFile) {
    Write-Host "Applying identity from partner-identity.json" -ForegroundColor Gray
    $id = Get-Content $identityFile -Raw | ConvertFrom-Json
    [xml]$xml = Get-Content $manifestSrc
    if ($id.Name) { $xml.Package.Identity.Name = $id.Name }
    if ($id.Publisher) { $xml.Package.Identity.Publisher = $id.Publisher }
    if ($id.Version) { $xml.Package.Identity.Version = $id.Version }
    $xml.Save((Join-Path $here "AppxManifest.generated.xml"))
    $manifestSrc = Join-Path $here "AppxManifest.generated.xml"
}

# 1) Store images
if (-not (Test-Path (Join-Path $here "Images\StoreLogo.png"))) {
    & (Join-Path $here "build_store_assets.ps1")
}

# 2) Publish app
Write-Host "[1/4] Publishing app win-x64 self-contained..." -ForegroundColor Yellow
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish (Join-Path $projectRoot "FCZBroadcaster.csproj") `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    /p:PublishSingleFile=false `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# 3) Restore MakeAppx via lightweight SdkTools project
Write-Host "[2/4] Restoring MakeAppx (SDK BuildTools NuGet)..." -ForegroundColor Yellow
dotnet restore (Join-Path $here "SdkTools\SdkTools.csproj")
if ($LASTEXITCODE -ne 0) { throw "SDK tools restore failed" }

$makeappx = Get-ChildItem (Join-Path $here "packages\microsoft.windows.sdk.buildtools") -Recurse -Filter "makeappx.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } |
    Select-Object -First 1
if (-not $makeappx) {
    $makeappx = Get-ChildItem (Join-Path $here "packages\microsoft.windows.sdk.buildtools") -Recurse -Filter "makeappx.exe" -ErrorAction SilentlyContinue |
        Select-Object -First 1
}
if (-not $makeappx) {
    Write-Host "MakeAppx not found. Install Windows 10/11 SDK or run GitHub Actions workflow." -ForegroundColor Red
    exit 1
}
Write-Host "  MakeAppx: $($makeappx.FullName)" -ForegroundColor Gray

# 4) Stage package layout
Write-Host "[3/4] Staging MSIX layout..." -ForegroundColor Yellow
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir "FCZBroadcaster") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir "Images") | Out-Null

Copy-Item $manifestSrc (Join-Path $stageDir "AppxManifest.xml") -Force
Copy-Item (Join-Path $here "Images\*") (Join-Path $stageDir "Images") -Force
Copy-Item "$publishDir\*" (Join-Path $stageDir "FCZBroadcaster") -Recurse -Force

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
$verShort = ($Version -replace '\.0$', '') -replace '^(\d+\.\d+\.\d+).*', '$1'
if ($Version -match '^(\d+)\.(\d+)\.(\d+)') { $verShort = "$($Matches[1]).$($Matches[2]).$($Matches[3])" }
$msixPath = Join-Path $outputDir "FCZBroadcaster_v${verShort}_x64.msix"
if (Test-Path $msixPath) { Remove-Item $msixPath -Force }

# 5) Pack MSIX
Write-Host "[4/4] Packing MSIX..." -ForegroundColor Yellow
& $makeappx.FullName pack /d $stageDir /p $msixPath /o
if ($LASTEXITCODE -ne 0) { throw "MakeAppx pack failed" }

$sizeMb = [math]::Round((Get-Item $msixPath).Length / 1MB, 2)
Write-Host ""
Write-Host "SUCCESS - Store package ready:" -ForegroundColor Green
Write-Host "  $msixPath" -ForegroundColor White
Write-Host "  Size: $sizeMb MB" -ForegroundColor Gray
Write-Host ""
Write-Host "Upload this .msix file to Partner Center (Packages page)." -ForegroundColor Cyan
Write-Host "Microsoft re-signs it - no certificate needed." -ForegroundColor Cyan
Write-Host ""
Write-Host "Before upload: copy Name + Publisher from Partner Center into partner-identity.json" -ForegroundColor Yellow
Write-Host "========================================" -ForegroundColor Cyan
