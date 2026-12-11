# PCMan Cryo Pro (Windows & Linux)

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512bd4)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Portfolio Hub](https://img.shields.io/badge/Portfolio-PCMan-0ea5e9)](https://abdelrahmanabuzed-onepice.github.io/#pcman)

**PCMan Cryo Pro** is a lightweight, dark-themed PC/Laptop **Thermal, Memory, Gaming, and Diagnostics Command Center** built with **.NET 8** (WPF-UI on Windows + Avalonia UI on Linux).

## Download Pre-Built Releases

The latest published binaries are the **[v1.25.0 release](https://github.com/abdelrahmanabuzed-onepice/PCMan/releases/latest)** (published 2026-12-03):

- **Windows Standalone (`win-x64`, self-contained, no runtime needed):** `PCMan_v1.25.0_Standalone_win-x64.exe`
- **Windows Lite (`win-x64`, requires .NET 8 Desktop Runtime):** `PCMan_v1.25.0_Lite_win-x64.exe`
- **Linux Standalone (`linux-x64`, Avalonia UI):** `PCMan_v1.24.2_Standalone_linux-x64`

> **Version note:** the source in this repo is at `2.30.0` (`PCMan.csproj`), so the published binaries are older than the current source. Build from source with the commands below to run `2.30.0`.

> **Note:** On Windows, launching `PCMan` requests Administrator privileges (`requireAdministrator` in `app.manifest`) so `LibreHardwareMonitorLib` and WMI/power-plan controls can read hardware sensors and manage cooling profiles.

## Key Features

- **Cryo Command Center (Dashboard & Mini HUD)**: Live CPU/GPU/RAM telemetry, 40-sample sparkline graphs, dynamic cooling turbine speed & thermal glow, Session Min/Avg/Peak strip, Floating Mini HUD (`Ctrl+M`), Always-on-Top Pin (`Ctrl+T`), Quick Command Palette (`Ctrl+K`), Global Health Score (`0–100`), persistent Auto-Pilot settings, Auto-Game Boost detector, Activity Timeline log, Before-vs-After optimization diff, and GitHub Auto-Update checker.
- **Performance & Cooling Controls**:
  - **Silent Cool (`85%` + Passive Cooling)**: Stops hot Turbo Boost spikes & reduces fan noise.
  - **Cool Down (`70%` + Active Cooling)**: Triggers ACPI Active Cooling to spin fans earlier.
  - **BIOS Fan Always On (HP OEM WMI)**: Attempts to toggle `Fan Always On while on AC Power` directly via `root\HP\InstrumentedBIOS`.
  - **Stable Gaming (`85–100%` + Core Parking `100%`)**: Prevents clock dips during gaming.
  - **RAM Flush, Process Search & Core Affinity**: Win32 working-set trimming, live process search, `Cores-2` affinity guard, safe non-Windows background app closer (with optional `Include AI & Heavy Apps` toggle), and per-process Priority/Trim/Folder/End Task.
- **Games Library**: Auto-scans Steam & Epic Games + custom `.exe` support, Windows Game Mode toggle, and Auto Power Boost on launch.
- **Network, DNS Benchmark & Ping Guard**: Live latency probing, parallel DNS benchmark (Cloudflare, Google, Quad9, OpenDNS) with 1-click `netsh` Apply / DHCP Reset, real-time Download/Upload bandwidth speedometer, DNS Flush, Winsock Reset, and active listening TCP ports.
- **System Hub & Hardware Inspector**: Drive capacity bars, Disk SMART/NVMe health, Hardware Drivers audit (>2 years flagging), Installed Apps uninstaller helper, Downloads SHA-256 duplicate & stale installer (`>30d`) hunter, Recycle Bin empty, Large File Hunter (`>100 MB`), Update/Shader Cache cleaner, Battery Wear Level & `batteryreport`, and Startup Manager.
- **Log Scanner (For Any AI)**: Scans recent Windows `System` error events (`journalctl` / `dmesg` on Linux) + sanitized hardware snapshot and copies a ready-to-paste prompt for any AI assistant.
- **Pro Tools, Security Audit & Diagnostics**: Gaming registry & latency tweaker (Game DVR, 1:1 Raw Mouse, Network Throttling, HAGS status), Windows Security Health Auditor (`0–100` score across UAC/Firewall/AV/Reboot/SMBv1), safe browser/app cache cleaner (cookies/passwords untouched), User `PATH` cleaner, 3rd-party Scheduled Tasks auditor, 4 live Designer Themes (`Cryo Cyan`, `Obsidian Gold`, `Crimson ROG`, `Emerald Matrix`), quick admin/UEFI launchers, 180-frame CPU pacing & 128 MB RAM benchmark, `SFC` / `DISM`, Markdown Audit Bundle + Dark HTML/JSON exports, Port Killer, SHA-256 verifier, and Windows Services trimmer.

## Build from Source

### Windows (`.NET 8 Desktop SDK`)
```powershell
dotnet restore PCMan.sln
dotnet build PCMan.sln --no-restore -c Release
dotnet test PCMan.sln --no-build -c Release
.\Scripts\Publish-To-Desktop.ps1 -Version "2.30.0" -DualRelease
```

### Linux (`Avalonia UI` — [PCMan.Linux v2.29.0](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux))
```bash
git clone https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux.git
cd PCMan.Linux
dotnet test PCMan.Linux.sln -c Release
dotnet publish PCMan.Linux.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
chmod +x PCMan
./PCMan
```

See [ARCHITECTURE.md](ARCHITECTURE.md) for MVVM structure, telemetry fallback layers, and safety guardrails, [RELEASES.md](RELEASES.md) for the full 20+ release feature history, and [LICENSE](LICENSE) for MIT licensing.

---

## Author, Portfolio & Bilingual Summary (نبذة عربية)

Built and maintained by **Abdelrahman Abouzed** — [GitHub `@abdelrahmanabuzed-onepice`](https://github.com/abdelrahmanabuzed-onepice) • [PCMan Portfolio Hub](https://abdelrahmanabuzed-onepice.github.io/#pcman) • [PCMan Linux Edition](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux) • [Windows Forensics Toolkit](https://github.com/abdelrahmanabuzed-onepice/windows-forensics-toolkit).

**بالعربية:** تطبيق **PCMan Cryo Pro** لمراقبة حرارة المعالج وكارت الشاشة والرامات وإدارة الطاقة والتبريد وفحص الأمان وبرامج بدء التشغيل على نظامي **Windows (.NET 8 WPF-UI)** و**Linux (Avalonia UI)** بدون أدوات تجسس مع تصدير تقارير آمن.
