<#
.SYNOPSIS
    Publishes PCMan as a single-file win-x64 .exe into -OutputDirectory (defaults to Desktop\PCMan\v<Version>).
    Use -DualRelease to build both Lite (~10 MB) and Standalone (~72 MB) for GitHub Releases.
    Does not modify PCMan.csproj unless -UpdateProjectVersion is explicitly specified.
#>
param(
    [string]$Version = "",
    [string]$OutputDirectory = "",
    [switch]$SelfContained,
    [switch]$DualRelease,
    [switch]$UpdateProjectVersion
)

$ErrorActionPreference = "Stop"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
Set-Location $ProjectRoot

$dotnetExe = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnetExe)) { $dotnetExe = "dotnet" }

$csprojPath = Join-Path $ProjectRoot "PCMan.csproj"
$csprojText = [System.IO.File]::ReadAllText($csprojPath)
if ([string]::IsNullOrWhiteSpace($Version)) {
    if ($csprojText -match '<Version>([^<]+)</Version>') {
        $Version = $Matches[1].Trim()
    } else {
        $Version = "2.31.0"
    }
}

if ($UpdateProjectVersion) {
    $csprojText = $csprojText -replace '<Version>[^<]+</Version>', "<Version>$Version</Version>"
    $csprojText = $csprojText -replace '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$Version.0</AssemblyVersion>"
    $csprojText = $csprojText -replace '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$Version.0</FileVersion>"
    $csprojText = $csprojText.TrimEnd() + "`r`n"
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($csprojPath, $csprojText, $utf8NoBom)
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $desktopBase = Join-Path ([Environment]::GetFolderPath("Desktop")) "PCMan"
    $versionFolder = Join-Path $desktopBase "v$Version"
} else {
    $versionFolder = $OutputDirectory
}

function Invoke-PublishVariant {
    param([bool]$IsSelfContained, [string]$Suffix)

    $scFlag = if ($IsSelfContained) { "true" } else { "false" }
    $compFlag = if ($IsSelfContained) { "true" } else { "false" }
    $stagingKey = if ([string]::IsNullOrEmpty($Suffix)) { "Single" } else { $Suffix }
    $stagingFolder = Join-Path $ProjectRoot "artifacts\publish_v${Version}_$stagingKey"
    if (Test-Path $stagingFolder) { Remove-Item $stagingFolder -Recurse -Force }

    Write-Host "[PCMan] Publishing v$Version ($stagingKey, SelfContained=$scFlag)..." -ForegroundColor Cyan
    $publishOutput = & $dotnetExe publish "PCMan.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained $scFlag `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=$compFlag `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -o $stagingFolder 2>&1

    if ($LASTEXITCODE -ne 0) {
        $publishOutput | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        throw "Publish failed for v$Version ($stagingKey) with exit code $LASTEXITCODE."
    }

    $builtExe = Join-Path $stagingFolder "PCMan.exe"
    if (-not (Test-Path $builtExe) -or (Get-Item $builtExe).Length -le 0) {
        throw "Publish produced missing or empty executable at $builtExe."
    }

    $finalName = if ([string]::IsNullOrEmpty($Suffix)) { "PCMan_v${Version}_win-x64.exe" } else { "PCMan_v${Version}_${Suffix}_win-x64.exe" }
    return [PSCustomObject]@{
        StagingFolder = $stagingFolder
        BuiltExe      = $builtExe
        FinalName     = $finalName
    }
}

$stagedVariants = @()
try {
    if ($DualRelease) {
        $stagedVariants += Invoke-PublishVariant -IsSelfContained $false -Suffix "Lite"
        $stagedVariants += Invoke-PublishVariant -IsSelfContained $true -Suffix "Standalone"
    } else {
        $stagedVariants += Invoke-PublishVariant -IsSelfContained ([bool]$SelfContained) -Suffix ""
    }

    if (Test-Path $versionFolder) { Remove-Item $versionFolder -Recurse -Force }
    New-Item -ItemType Directory -Path $versionFolder -Force | Out-Null

    foreach ($variant in $stagedVariants) {
        $finalExe = Join-Path $versionFolder $variant.FinalName
        Copy-Item $variant.BuiltExe $finalExe -Force
        $sizeMb = [math]::Round((Get-Item $finalExe).Length / 1MB, 1)
        Write-Host "[PCMan] Ready ($sizeMb MB): $finalExe" -ForegroundColor Green
    }
} finally {
    foreach ($variant in $stagedVariants) {
        if (Test-Path $variant.StagingFolder) {
            Remove-Item $variant.StagingFolder -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
