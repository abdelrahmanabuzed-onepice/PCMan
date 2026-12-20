# PCMan Cryo Pro — Release History (v1.2.0 → v2.31.0)

## v2.x Progressive Feature Evolution — 32 Releases (`v2.0.0` → `v2.31.0`)

### Wave 1 — Live Visuals, Mini HUD & Controls (`v2.0.0` – `v2.4.0`)
| Version | Highlight Feature | Key Additions |
| :--- | :--- | :--- |
| **v2.0.0** | **Live Telemetry Sparkline Graphs** | 40-sample rolling `<Polyline>` sparklines for CPU Load, GPU Load, and RAM on Dashboard (`SparklineHelper`) |
| **v2.1.0** | **Floating Mini HUD Overlay** | Borderless, draggable, always-on-top compact gaming overlay (`MiniHudWindow`) with 1-click Cool button |
| **v2.2.0** | **Dynamic Turbine Speed & Thermal Glow** | Fan animation `Storyboard` dynamically scales speed (`0.65x–2.8x`) and color (`#00E5FF` / `#F59E0B` / `#EF4444`) with live temp/load |
| **v2.3.0** | **Session Min / Avg / Peak Tracker** | Live session Min/Avg/Peak CPU Temp, Peak Clock, and Peak RAM summary strip with Reset button |
| **v2.4.0** | **Global Shortcuts & Window Pin** | `F5` Refresh, `Ctrl+Shift+O` Optimize, `Ctrl+M` Mini HUD, `Ctrl+T` Always-on-Top Pin toggle |

### Wave 2 — Auto-Pilot, Persistence & Game Detection (`v2.5.0` – `v2.9.0`)
| Version | Highlight Feature | Key Additions |
| :--- | :--- | :--- |
| **v2.5.0** | **Persistent Settings Engine** | JSON settings store in `%LocalAppData%\PCMan\settings.json` with automatic bounds clamping |
| **v2.6.0** | **Auto-Game Process Detector** | Detects active PC games (`CS2`, `VALORANT`, `GTA V`, `Cyberpunk`, `Fortnite`, etc.), auto-boosts on launch & auto-restores on exit |
| **v2.7.0** | **Configurable Thresholds & Polling** | Sliders for Thermal Trigger (`70–95°C`), RAM Watchdog (`1.0–4.0 GB`), and Polling Speed (`1000–5000 ms`) |
| **v2.8.0** | **Activity Timeline & Audit Log** | Persistent timestamped `%LocalAppData%\PCMan\Logs\activity.log` + live Dashboard feed with Clear button |
| **v2.9.0** | **Scheduled Periodic Maintenance** | Optional interval-based background RAM trim & temp cleanup without interrupting active apps |

### Wave 3 — Gaming Tweaks, Security & Network (`v2.10.0` – `v2.14.0`)
| Version | Highlight Feature | Key Additions |
| :--- | :--- | :--- |
| **v2.10.0** | **Gaming Registry & Latency Tweaker** | Toggle Game DVR Capture, Raw 1:1 Mouse Input (no accel), Network Throttling Index, and HAGS status reader |
| **v2.11.0** | **Windows Security Health Auditor** | Checks UAC, Firewall profiles, Registered Antivirus, Pending Reboot, and SMBv1 with a `0–100` Security Score |
| **v2.12.0** | **DNS Benchmark & Fast-Switch** | Parallel 3-ping benchmark for Cloudflare, Google, Quad9, and OpenDNS + 1-click `netsh` Apply / Reset DHCP |
| **v2.13.0** | **Live Bandwidth Speedometer** | Real-time `IPv4InterfaceStatistics` Download & Upload throughput (`Mbps`) on active adapter |
| **v2.14.0** | **Deep Browser & App Cache Cleaner** | Safe cache-only cleanup (never touches cookies/passwords) for Chrome, Edge, Brave, Discord, Steam Web, and VS Code |

### Wave 4 — Storage SMART, Drivers, Apps & Duplicates (`v2.15.0` – `v2.19.0`)
| Version | Highlight Feature | Key Additions |
| :--- | :--- | :--- |
| **v2.15.0** | **Disk SMART / NVMe Health** | Reads `MSFT_PhysicalDisk` Media Type (`SSD / NVMe / HDD`) and Health Status (`Healthy / Warning`) |
| **v2.16.0** | **Key Hardware Drivers Audit** | Audits Display, Network, Audio, Storage, and Bluetooth drivers via `Win32_PnPSignedDriver` & flags drivers > 2 years old |
| **v2.17.0** | **Installed Apps Uninstaller Helper** | Reads HKLM/HKCU Uninstall keys with live search, publisher, size MB, and 1-click Launch Uninstaller |
| **v2.18.0** | **Process Search & Core Affinity (`Cores-2`)** | Live process filter box + safe CPU affinity button reserving 2 cores for Windows stability |
| **v2.19.0** | **Downloads Duplicate & Stale Installer Hunter** | SHA-256 exact duplicate finder & old installer (`>30d`) detector in Downloads with 1-click delete |

### Wave 5 — Power User, Themes & Command Palette (`v2.20.0` – `v2.24.0`)
| Version | Highlight Feature | Key Additions |
| :--- | :--- | :--- |
| **v2.20.0** | **User PATH Inspector & Cleaner** | Validates every User `PATH` folder and removes broken/missing entries in 1 click |
| **v2.21.0** | **3rd-Party Scheduled Tasks Auditor** | Lists non-Microsoft Windows Scheduled Tasks (`schtasks`) with safe Disable control |
| **v2.22.0** | **4 Live Designer Deep-Dark Themes** | Switch live between `Cryo Cyan`, `Obsidian Gold`, `Crimson ROG`, and `Emerald Matrix` (persisted in settings) |
| **v2.23.0** | **Quick Command Palette (`Ctrl+K`)** | Keyboard-driven instant search overlay to jump to any page or run any cooling/network/theme action |
| **v2.24.0** | **Quick Admin Tools & Reboot-to-BIOS** | 1-click Task Manager, Resource Monitor, Device Manager, Event Viewer, and confirmed Reboot to UEFI/BIOS |

### Wave 6 — Auto-Updater, Diff, Audit & Flagship (`v2.25.0` – `v2.31.0`)
| Version | Highlight Feature | Key Additions |
| :--- | :--- | :--- |
| **v2.25.0** | **GitHub Auto-Update Checker** | Checks GitHub Releases API with semantic version comparison and direct release link opener |
| **v2.26.0** | **Before-vs-After Optimization Diff** | Displays exact RAM GB and CPU °C delta before and after every Smart Optimize pass |
| **v2.27.0** | **Comprehensive Markdown Audit Bundle** | Exports full Hardware + Live Telemetry + System Error Logs `.md` audit report to Desktop |
| **v2.28.0** | **Expanded Automated xUnit Test Suite** | 100+ unit tests covering Sparklines, Settings clamping, Activity Log, Themes, SemVer, and Snapshot Diff |
| **v2.29.0** | **PCMan Cryo Pro v2 Flagship** | Clean 0-warning Release build, 100% test pass, DualRelease (`Lite` + `Standalone`) ready for GitHub |
| **v2.30.0** | **Live CSV Telemetry Recorder** | Thread-safe, culture-invariant live CSV session recorder (`%LocalAppData%\PCMan\Logs\telemetry_*.csv`) with 1-click Start/Stop & Logs Folder opener |
| **v2.31.0** | **Security, Power-Baseline & Sensor Close-Out** | Non-reparse cache/temp/Downloads guards (OneDrive cloud tag safe), automatic AC/DC processor power baseline capture & restore (Thermal Guard hysteresis, Game exit, `OnExit`), honest SecurityCenter2 `productState` AV check, `powercfg /import + /setactive`, `netsh`/`sc.exe` exit verification, exact `Turbo Max` `100–100%` profile execution, non-guessed sensor attribution (`N/A`), wired JSON Export / Auto Maintenance / Startup Risk & Aged Driver UI badges, and 167 xUnit tests |

---

## v1.x Foundation Releases (`v1.0.0` → `v1.25.0`)
- **`v1.0.0` – `v1.1.1`**: Core `.NET 8` WPF-UI shell, Universal multi-layer ACPI thermal & PerformanceCounter clock engine, Silent Cool & Stable Gaming modes, Obsidian luxury branding.
- **`v1.2.0` – `v1.21.0`**: 20 progressive feature builds covering Network & Ping Guard, Storage & Recycle Bin, Battery Intelligence, Startup Manager, Privacy Cleaner, Built-in Benchmark, Services Trimmer, Profiles & Dark HTML Reports.
- **`v1.22.0` – `v1.25.0`**: Custom 3D Cryo Turbine icon & dark liquid-cooling background, Windows Log Scanner for any AI, Global smooth scrolling fix, Linux Avalonia port (`PCMan.Linux`), and HP WMI `BIOS Fan Always On`.
