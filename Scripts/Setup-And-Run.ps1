<#
.SYNOPSIS
    Pre-flight setup, NuGet restore, Release build, and elevated launch for PCMan.
#>
$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
Set-Location $ProjectRoot

Write-Host "[PCMan] Checking .NET 8 SDK..." -ForegroundColor Cyan
$dotnetExe = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnetExe)) {
    $dotnetExe = "dotnet"
}

$sdks = & $dotnetExe --list-sdks 2>$null
if (-not ($sdks -match "^8\.")) {
    Write-Host "[PCMan] .NET 8 SDK not found. Installing via winget..." -ForegroundColor Yellow
    winget install --id Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements
}

Write-Host "[PCMan] Restoring NuGet packages & building Release..." -ForegroundColor Cyan
& $dotnetExe restore PCMan.csproj
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE." }
& $dotnetExe build PCMan.csproj -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE." }

$exePath = Join-Path $ProjectRoot "bin\Release\net8.0-windows\PCMan.exe"
if (Test-Path $exePath) {
    Write-Host "[PCMan] Launching PCMan as Administrator..." -ForegroundColor Green
    Start-Process -FilePath $exePath -Verb RunAs
} else {
    Write-Error "Build succeeded but executable not found at $exePath"
}
