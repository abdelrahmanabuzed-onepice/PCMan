# PCMan Cryo Pro (Windows & Linux)

**PCMan Cryo Pro** is a lightweight, dark-themed PC/Laptop **Thermal, Memory, Gaming, and Diagnostics Command Center** built with **.NET 8** (WPF-UI on Windows + Avalonia UI on Linux).

## Key Features

- **Cryo Command Center (Dashboard)**: Live CPU/GPU/RAM telemetry, multi-layer universal Windows thermal zones & clock fallback, animated cooling turbines, Global Health Score (`0–100`), Auto Thermal Guard (`82°C`), and Auto-RAM Watchdog (`< 1.5 GB` free).
- **Performance & Cooling Controls**:
  - **Silent Cool (`85%` + Passive Cooling)**: Stops hot Turbo Boost spikes & reduces fan noise.
  - **Cool Down (`70%` + Active Cooling)**: Triggers ACPI Active Cooling to spin fans earlier.
  - **BIOS Fan Always On (HP OEM WMI)**: Attempts to toggle `Fan Always On while on AC Power` directly via `root\HP\InstrumentedBIOS`.
  - **Stable Gaming (`85–100%` + Core Parking `100%`)**: Prevents clock dips during gaming.
  - **RAM Flush & Bloat Killer**: Win32 working-set trimming + safe non-Windows background app closer (with optional `Include AI & Heavy Apps` toggle) + per-process Priority/Trim/Folder/End Task.
- **Games Library**: Auto-scans Steam & Epic Games + custom `.exe` support, Windows Game Mode toggle, and Auto Power Boost on launch.
- **Network & Ping Guard**: Live latency probing, DNS Flush, Winsock Reset, and active listening TCP ports.
- **System Hub**: Drive capacity bars, Recycle Bin empty, Large File Hunter (`>100 MB`), Update/Shader Cache cleaner, Battery Wear Level & `batteryreport`, and Startup Manager.
- **Log Scanner (For Any AI)**: Scans recent Windows `System` error events (`journalctl` / `dmesg` on Linux) + hardware snapshot and copies a ready-to-paste prompt for any AI assistant.
- **Diagnostics, Benchmark & Pro Tools**: Built-in 180-frame CPU pacing & 128 MB RAM bandwidth benchmark, `SFC` / `DISM` launchers, Dark HTML & JSON report exports, Port Killer, SHA-256 verifier, and Windows Services trimmer.

## Build from Source

### Windows (`.NET 8 Desktop SDK`)
```powershell
.\Scripts\Publish-To-Desktop.ps1 -Version "1.25.0" -DualRelease
```

### Linux (`Avalonia UI` in `../PCMan.Linux`)
```bash
dotnet publish PCMan.Linux.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
chmod +x PCMan
./PCMan
```

See [RELEASES.md](RELEASES.md) for the full 20+ release feature history.
