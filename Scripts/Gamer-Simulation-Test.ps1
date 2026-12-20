<#
.SYNOPSIS
    Real-world Gamer Simulation & Hardware Telemetry Benchmark for PCMan.
    Supports fast verification (-DurationMinutes 1) or full 30-minute soak (-DurationMinutes 30).
#>
param(
    [double]$DurationMinutes = 0.75
)

$ErrorActionPreference = "SilentlyContinue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot
$LogDir = Join-Path $ProjectRoot "Logs"
New-Item -ItemType Directory -Path $LogDir -Force | Out-Null
$CsvPath = Join-Path $LogDir "gamer_sim_report.csv"

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class Win32Mem {
    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool EmptyWorkingSet(IntPtr hProcess);
}
"@

function Get-LiveTelemetry {
    $tzAll = @(Get-CimInstance Win32_PerfFormattedData_Counters_ThermalZoneInformation)
    $tz = $tzAll | Where-Object { $_.Name -match "CPU" } | Select-Object -First 1
    if (-not $tz) {
        $tz = $tzAll | Where-Object { $_.Temperature -gt 273 } | Sort-Object Temperature -Descending | Select-Object -First 1
    }
    $cpuTemp = if ($tz) { [math]::Round($tz.Temperature - 273.15, 1) } else { 0 }

    $perf = (Get-Counter '\Processor Information(_Total)\% Processor Performance').CounterSamples[0].CookedValue
    $baseClock = (Get-CimInstance Win32_Processor | Select-Object -First 1).MaxClockSpeed
    $clockMhz = [math]::Round($baseClock * ($perf / 100.0), 0)

    $os = Get-CimInstance Win32_OperatingSystem
    $freeRamGb = [math]::Round($os.FreePhysicalMemory / 1MB, 2)

    [PSCustomObject]@{
        Timestamp = (Get-Date).ToString("HH:mm:ss")
        CpuTempC  = $cpuTemp
        ClockMhz  = $clockMhz
        FreeRamGB = $freeRamGb
    }
}

function Invoke-FramePacingWorkload {
    param([int]$Frames = 180)
    $sw = [System.Diagnostics.Stopwatch]::new()
    $frameTimes = [System.Collections.Generic.List[double]]::new()

    # Light multi-core + frame-tick simulation
    for ($i = 0; $i -lt $Frames; $i++) {
        $sw.Restart()
        $acc = 0.0
        for ($j = 0; $j -lt 18000; $j++) {
            $acc += [math]::Sqrt($j + 1)
        }
        $sw.Stop()
        $frameTimes.Add($sw.Elapsed.TotalMilliseconds)
    }

    $sorted = $frameTimes | Sort-Object
    $avg = [math]::Round(($frameTimes | Measure-Object -Average).Average, 2)
    $p95Idx = [int][math]::Floor($sorted.Count * 0.95)
    $p95 = [math]::Round($sorted[$p95Idx], 2)
    $max = [math]::Round($sorted[-1], 2)

    [PSCustomObject]@{ AvgMs = $avg; P95Ms = $p95; MaxSpikeMs = $max }
}

$records = @()

Write-Host "=== PCMan Gamer Simulation ($DurationMinutes min) ===" -ForegroundColor Cyan

# Phase 1: Baseline before optimization
$t1 = Get-LiveTelemetry
$f1 = Invoke-FramePacingWorkload -Frames 180
$records += [PSCustomObject]@{ Phase = "1_Baseline"; Timestamp = $t1.Timestamp; CpuTempC = $t1.CpuTempC; ClockMhz = $t1.ClockMhz; FreeRamGB = $t1.FreeRamGB; AvgFrameMs = $f1.AvgMs; P95FrameMs = $f1.P95Ms; MaxSpikeMs = $f1.MaxSpikeMs }
Write-Host "[Phase 1 - Baseline]   Temp: $($t1.CpuTempC)C | Clock: $($t1.ClockMhz) MHz | FreeRAM: $($t1.FreeRamGB) GB | FrameAvg: $($f1.AvgMs)ms | P95: $($f1.P95Ms)ms | Spike: $($f1.MaxSpikeMs)ms"

# Phase 2: Gamer flushes RAM working sets
$flushedCount = 0
foreach ($p in (Get-Process)) {
    if ($p.Id -gt 4) {
        if ([Win32Mem]::EmptyWorkingSet($p.Handle)) { $flushedCount++ }
    }
}
Start-Sleep -Seconds 2
$t2 = Get-LiveTelemetry
Write-Host "[Phase 2 - RAM Flush]  Trimmed $flushedCount processes | FreeRAM now: $($t2.FreeRamGB) GB (Delta: $([math]::Round($t2.FreeRamGB - $t1.FreeRamGB, 2)) GB)"

# Capture pre-test AC processor indices so end-of-benchmark restore preserves the user's real scheme settings
function Get-PowerAcIndex {
    param([string]$SettingGuid, [int]$Fallback)
    $raw = (& powercfg /query SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 $SettingGuid 2>$null | Out-String)
    $matchesHex = [regex]::Matches($raw, '0x([0-9a-fA-F]+)')
    if ($matchesHex.Count -ge 2) {
        $ac = [Convert]::ToInt32($matchesHex[$matchesHex.Count - 2].Groups[1].Value, 16)
        if ($ac -ge 0 -and $ac -le 100) { return $ac }
    }
    return $Fallback
}
$origMinAc = Get-PowerAcIndex -SettingGuid "893dee8e-2bef-41e0-89c6-b55d0929964c" -Fallback 5
$origMaxAc = Get-PowerAcIndex -SettingGuid "bc5038f7-23e0-4960-96da-33abaf5935ec" -Fallback 100
$origCoreAc = Get-PowerAcIndex -SettingGuid "0cc5b647-c1df-4637-891a-dec35c318583" -Fallback 10

# Phase 3: Dynamic CPU Cap Test (powercfg)
$capApplied = $false
powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec 80 2>$null
if ($LASTEXITCODE -eq 0) {
    powercfg /setactive SCHEME_CURRENT 2>$null
    $capApplied = $true
}
Start-Sleep -Seconds 2
$t3 = Get-LiveTelemetry
$f3 = Invoke-FramePacingWorkload -Frames 180
$records += [PSCustomObject]@{ Phase = "3_CoolCap80"; Timestamp = $t3.Timestamp; CpuTempC = $t3.CpuTempC; ClockMhz = $t3.ClockMhz; FreeRamGB = $t3.FreeRamGB; AvgFrameMs = $f3.AvgMs; P95FrameMs = $f3.P95Ms; MaxSpikeMs = $f3.MaxSpikeMs }
Write-Host "[Phase 3 - Cool 80%]   powercfg=$capApplied | Temp: $($t3.CpuTempC)C | Clock: $($t3.ClockMhz) MHz | FreeRAM: $($t3.FreeRamGB) GB | FrameAvg: $($f3.AvgMs)ms | P95: $($f3.P95Ms)ms"

# Phase 4: Gamer enables Stable Gaming (Min 85%, Max 100%, Core Parking 100%) & runs sustained soak loop
if ($capApplied) {
    powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 893dee8e-2bef-41e0-89c6-b55d0929964c 85 2>$null
    powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec 100 2>$null
    powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 0cc5b647-c1df-4637-891a-dec35c318583 100 2>$null
    powercfg /setactive SCHEME_CURRENT 2>$null
}

$soakSeconds = [math]::Max(10, [int]($DurationMinutes * 60) - 10)
$endTime = (Get-Date).AddSeconds($soakSeconds)
$step = 1
while ((Get-Date) -lt $endTime) {
    $fs = Invoke-FramePacingWorkload -Frames 120
    $ts = Get-LiveTelemetry
    $records += [PSCustomObject]@{ Phase = "4_GamingSoak_$step"; Timestamp = $ts.Timestamp; CpuTempC = $ts.CpuTempC; ClockMhz = $ts.ClockMhz; FreeRamGB = $ts.FreeRamGB; AvgFrameMs = $fs.AvgMs; P95FrameMs = $fs.P95Ms; MaxSpikeMs = $fs.MaxSpikeMs }
    Write-Host "[Phase 4 - Soak #$step]    Temp: $($ts.CpuTempC)C | Clock: $($ts.ClockMhz) MHz | FreeRAM: $($ts.FreeRamGB) GB | FrameAvg: $($fs.AvgMs)ms | P95: $($fs.P95Ms)ms | Spike: $($fs.MaxSpikeMs)ms"
    $step++
    Start-Sleep -Seconds 3
}

# Restore pre-benchmark processor indices at end of benchmark
if ($capApplied) {
    powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 893dee8e-2bef-41e0-89c6-b55d0929964c $origMinAc 2>$null
    powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec $origMaxAc 2>$null
    powercfg /setacvalueindex SCHEME_CURRENT 54533251-82be-4824-96c1-47b60b740d00 0cc5b647-c1df-4637-891a-dec35c318583 $origCoreAc 2>$null
    powercfg /setactive SCHEME_CURRENT 2>$null
}

$records | Export-Csv -Path $CsvPath -NoTypeInformation -Encoding UTF8
Write-Host "=== Simulation Complete. Report saved to: $CsvPath ===" -ForegroundColor Green
