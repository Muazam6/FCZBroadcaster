# FCZ Broadcaster - build and launch for testing (no Visual Studio needed)
$ErrorActionPreference = "Continue"
$here = $PSScriptRoot
$log = Join-Path $here "test_build_log.txt"
"=== FCZ test build $(Get-Date -Format s) ===" | Out-File $log -Encoding utf8

function Log($msg, $color = "Gray") { Write-Host $msg -ForegroundColor $color; $msg | Out-File $log -Append -Encoding utf8 }

Log "FCZ Broadcaster - test build" Cyan

# 1) Find a .NET 8 SDK
$dotnet = $null
foreach ($cand in @("dotnet", "$env:USERPROFILE\dotnet\dotnet.exe", "$env:USERPROFILE\.dotnet\dotnet.exe", "$env:ProgramFiles\dotnet\dotnet.exe")) {
    try {
        $sdks = & $cand --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and ($sdks -match '^(8|9|10)\.')) { $dotnet = $cand; Log "SDKs found via ${cand}:`n$($sdks -join "`n")"; break }
    } catch { }
}
if (-not $dotnet) {
    Log "No .NET 8 SDK found on this PC." Yellow
    $ans = Read-Host "Install the .NET 8 SDK from Microsoft now with winget (about 200 MB)? [Y/N]"
    if ($ans -match '^[Yy]') {
        winget install --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements
        $env:Path = [System.Environment]::GetEnvironmentVariable("Path","Machine") + ";" + [System.Environment]::GetEnvironmentVariable("Path","User")
        $dotnet = "dotnet"
        Log "winget finished (exit $LASTEXITCODE)"
    } else {
        Log "Cancelled - .NET 8 SDK is required to build." Red
        Read-Host "Press Enter to close"; exit 1
    }
}

# 2) Close a running copy
Stop-Process -Name "FCZBroadcaster" -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 800

# 3) Build
Log "Building (Release)..." Yellow
& $dotnet build (Join-Path $here "FCZBroadcaster.csproj") -c Release -nologo -v minimal 2>&1 | Tee-Object -Variable buildOut | Out-Host
$buildOut | Out-File $log -Append -Encoding utf8
if ($LASTEXITCODE -ne 0) {
    Log "BUILD FAILED - details are in test_build_log.txt" Red
    Read-Host "Press Enter to close"; exit 1
}
Log "BUILD OK" Green

# 4) Launch
$exe = Get-ChildItem (Join-Path $here "bin\Release") -Recurse -Filter "FCZBroadcaster.exe" |
       Where-Object { $_.FullName -match 'net8\.0-windows' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $exe) { Log "Built, but FCZBroadcaster.exe was not found under bin\Release" Red; Read-Host "Press Enter"; exit 1 }
Log "Launching $($exe.FullName)" Green
Start-Process $exe.FullName -WorkingDirectory $exe.DirectoryName
Log "LAUNCHED"
Start-Sleep -Seconds 3
