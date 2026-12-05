# PCMan Cryo Pro (Windows & Linux)

**PCMan Cryo Pro** is a lightweight, dark-themed PC/Laptop **Thermal, Memory, Gaming, and Diagnostics Command Center** built with **.NET 8** (WPF-UI on Windows + Avalonia UI on Linux).

## Download Pre-Built Releases

Grab ready-to-run binaries from **[GitHub Releases (v1.25.0)](https://github.com/abdelrahmanabuzed-onepice/PCMan/releases/latest)**:

- **Windows Standalone (`win-x64`, self-contained, no runtime needed):** `PCMan_v1.25.0_Standalone_win-x64.exe`
- **Windows Lite (`win-x64`, requires .NET 8 Desktop Runtime):** `PCMan_v1.25.0_Lite_win-x64.exe`
- **Linux Standalone (`linux-x64`, Avalonia UI):** `PCMan_v1.24.2_Standalone_linux-x64`

> **Note:** On Windows, launching `PCMan` requests Administrator privileges (`requireAdministrator` in `app.manifest`) so `LibreHardwareMonitorLib` and WMI/power-plan controls can read hardware sensors and manage cooling profiles.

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
dotnet restore PCMan.sln
dotnet build PCMan.sln --no-restore -c Release
dotnet test PCMan.sln --no-build -c Release
.\Scripts\Publish-To-Desktop.ps1 -Version "1.25.0" -DualRelease
```

### Linux (`Avalonia UI` — [PCMan.Linux v1.24.2](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux))
```bash
git clone https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux.git
cd PCMan.Linux
dotnet test PCMan.Linux.sln -c Release
dotnet publish PCMan.Linux.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
chmod +x PCMan
./PCMan
```

See [ARCHITECTURE.md](ARCHITECTURE.md) for MVVM structure, telemetry fallback layers, and safety guardrails, [RELEASES.md](RELEASES.md) for the full 20+ release feature history, and [LICENSE](LICENSE) for MIT licensing.
