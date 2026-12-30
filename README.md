# PCMan Cryo Pro — Windows (.NET 8 WPF-UI, v2.31.0)

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512bd4)](https://dotnet.microsoft.com/)
[![WPF-UI 4](https://img.shields.io/badge/UI-WPF--UI_4.0.3-0ea5e9)](https://github.com/lepoco/wpfui)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Portfolio Hub](https://img.shields.io/badge/Portfolio-PCMan-0ea5e9)](https://abdelrahmanabuzed-onepice.github.io/#pcman)
[![Commercial Kit](https://img.shields.io/badge/Gumroad-Dual_OS_Commercial_Kit_%2439-ff90e8?logo=gumroad&logoColor=black)](https://abuzed17.gumroad.com/l/pcman-dotnet8-crossplatform-diagnostics-kit)

> **Commercial Windows + Linux Bundle:** Grab the packaged dual-OS (`WPF-UI` + `Avalonia UI 11`) source kit with commercial/agency license on **[Gumroad](https://abuzed17.gumroad.com/l/pcman-dotnet8-crossplatform-diagnostics-kit)**.

**PCMan Cryo Pro** (`v2.31.0`) is a dark-themed **Windows PC/Laptop Thermal, Memory, Gaming, and Diagnostics Command Center** built with **.NET 8 and WPF-UI**.

- **Companion Linux Edition (`.NET 8 + Avalonia UI 11`):** **[PCMan.Linux (`v2.31.0`)](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux)** *(hosted in a dedicated Linux repository; this `PCMan` repository contains the Windows `net8.0-windows` WPF-UI codebase)*

## Screenshots

| Cryo Command Center (Dashboard) | Pro Tools & Security Audit |
| :---: | :---: |
| ![PCMan Cryo Pro Dashboard](docs/screenshots/dashboard.png) | ![PCMan Cryo Pro Tools and Security Audit](docs/screenshots/pro_tools.png) |

## Download Pre-Built Releases

Grab ready-to-run Windows binaries from **[GitHub Releases (v2.31.0)](https://github.com/abdelrahmanabuzed-onepice/PCMan/releases/latest)**:

- **Windows Standalone (`win-x64`, self-contained, no runtime needed):** `PCMan_v2.31.0_Standalone_win-x64.exe`
- **Windows Lite (`win-x64`, requires .NET 8 Desktop Runtime):** `PCMan_v2.31.0_Lite_win-x64.exe`
- **Linux Standalone (`linux-x64`, Avalonia UI 11):** See **[PCMan.Linux Releases](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux)**

> **Privilege Note:** On Windows, launching `PCMan` requests Administrator privileges (`requireAdministrator` in `app.manifest`) so `LibreHardwareMonitorLib`, HP OEM WMI, and `powercfg`/`netsh` controls operate reliably. The title bar displays **`CRYO PRO • ADMIN`** when elevated and **`CRYO PRO • STANDARD`** if launched without elevation.

## Key Features

- **Cryo Command Center (Dashboard & Mini HUD):** Live CPU/GPU/RAM telemetry (`LibreHardwareMonitorLib` + WMI/PerformanceCounter fallbacks with explicit `N/A` when unmeasured), 40-sample sparklines, dynamic cooling turbine speed & thermal glow, Session Min/Avg/Peak strip, Floating Mini HUD (`Ctrl+M`), Always-on-Top Pin (`Ctrl+T`), Quick Command Palette (`Ctrl+K`), Global Health Score (`HEALTH --/100` until first sample), persistent Auto-Pilot settings (`Auto Thermal Guard` with `6 °C` release hysteresis, `Auto-RAM Watchdog` with `5 min` cooldown & `+0.5 GB` re-arm, `Auto Maintenance` interval slider), Auto-Game Boost detector, Activity Timeline log, live CSV Telemetry Recorder, Obsidian HTML & JSON Inventory exports, Before-vs-After optimization diff, and GitHub Auto-Update checker (`https://github.com`).
- **Performance & Cooling Controls:**
  - **Eco Travel / Silent AI (`65%` / `85%` + Passive Cooling), Stable Gaming (`85–100%`), Turbo Max (`100–100%`):** Applies exact processor AC/DC ranges and automatically restores the user's captured baseline on cooldown, game exit, or app exit (`OnExit`).
  - **Active Cool Down (`70%` + Active Cooling) & BIOS Fan Always On (HP OEM WMI):** Triggers ACPI Active Cooling or toggles HP `Fan Always On` via `root\HP\InstrumentedBIOS`.
  - **RAM Flush, Process Search & Core Affinity:** Win32 working-set trimming (protecting critical Windows processes, `PCMan`, and the active foreground window), live process search, `Cores-2` affinity guard, safe non-Windows background app closer, and per-process Priority/Trim/Folder/End Task.
- **Games Library:** Auto-scans Steam & Epic Games + custom `.exe` support, reads/syncs Windows Game Mode (`AutoGameModeEnabled`), validates targets before launch, and restores power baselines when detected games exit.
- **Network, DNS Latency & Ping Guard:** Live latency probing, parallel ICMP latency benchmark (Cloudflare, Google, Quad9, OpenDNS) with 1-click `netsh` Apply / DHCP Reset (verifying exit codes), real-time bandwidth speedometer, DNS Flush, Winsock Reset, and TCP listening port scope classification (`Loopback`, `Link-Local`, `Any/LAN`).
- **System Hub & Hardware Inspector:** Drive capacity bars, Disk SMART/NVMe health, Hardware Drivers audit (`>2Y` badge flagging), Installed Apps uninstaller helper (rejecting LOLBins/scripts), Downloads SHA-256 duplicate & stale installer (`>30d`) hunter (non-reparse + containment guarded), Recycle Bin empty, Large File Hunter (`>100 MB`), Update/Shader Cache cleaner, Battery Wear Level & `batteryreport`, and Startup Manager (`HKCU`, `HKCU RunOnce`, `HKLM`, `HKLM WOW64`, `Startup Folder`, `Common Startup Folder` with `High`/`Medium`/`Low` risk badges).
- **Log Scanner (For Any AI) & Diagnostics:** Scans recent Windows `System` error events + sanitized hardware snapshot (`[REDACTED-IP]`, secret/path scrubbing), 180-frame CPU pacing & 128 MB RAM benchmark, `SFC` / `DISM`, and atomic Markdown/TXT/HTML/JSON audit exports (OneDrive cloud-folder compatible).
- **Pro Tools & Security Audit:** Gaming registry & latency tweaker with pre-tweak baseline persistence, Windows Security Health Auditor (UAC, Firewall, active `AntiVirusProduct.productState`, Defender RTP, Secure Boot, RDP, SMBv1, Pending Reboot, LSASS `RunAsPPL`, WDigest — fail-closed without fabricated defaults), safe non-reparse browser/app cache cleaner, User `PATH` cleaner with mandatory `.bak` backups, 3rd-party Scheduled Tasks auditor, 4 live Designer Themes, quick admin/UEFI launchers, Port Killer, SHA-256 verifier, and Windows Services trimmer.

## What Was Fixed in v2.31.0 / ما تم حله

- **P0-1 / P0-4 — Filesystem & Elevation Hardening:** Replaced recursive temp/browser/Downloads cleanup with `EnumerateFilesNoReparseFollow` and containment + reparse guards (`TryDeleteFileCore`) to block NTFS junction traversal (`CWE-59`); validated `https://github.com` release URLs, blocked LOLBins (`rundll32`, `regsvr32`, scripts) in uninstall parsing, guarded Epic manifest `.exe` paths, and enforced `%LocalAppData%\PCMan\Backups\user-path.<timestamp>.bak` backups before User `PATH` edits.
- **P0-2 / P0-3 — Honest Telemetry, Power Baselines & Command Status:** Stopped fabricating `"Windows Security"` or passing UAC/Firewall defaults on WMI/registry errors and checked `AntiVirusProduct.productState` (`0x1000`); captured AC/DC processor baselines before capping and restored them automatically on thermal cooldown (`6 °C` hysteresis), guard disable, game exit, and `App.OnExit`; fixed `Turbo Max` (`100–100%`) profile range execution, `powercfg /import + /setactive`, and `netsh`/`sc.exe`/`PreFlight` exit-code verification.
- **P1 / P2 — Sensor Attribution, UI Wiring, OneDrive & Scope Fixes:** Kept `GPU Core` temp and `CPU Package` power strictly real (`N/A` when unavailable instead of Chassis Zone or Battery discharge); wired **JSON Export**, **Auto Maintenance** slider, Startup `RiskLevel` badges, aged driver `>2Y` flags, and dynamic turbine `ThermalBadgeColor`; allowed OneDrive cloud-placeholder reparse tags (`IO_REPARSE_TAG_CLOUD*`) while blocking junctions/symlinks; fixed IPv6 `::1` vs `fe80::` port scope labels; made `Publish-To-Desktop.ps1` non-mutating by default with `-OutputDirectory`; removed unused `Assets/hero_bg.png`; and verified **167 passing xUnit tests**.

**بالعربية:** يغلق التحديث **v2.31.0** ثغرات تتبّع الروابط (`Junctions/Symlinks`) أثناء تنظيف الكاش والملفات المؤقتة والتنزيلات، ويحفظ ويستعيد إعدادات طاقة المعالج الأصلية تلقائياً عند التبريد أو إغلاق الألعاب أو إغلاق التطبيق، ويلغي القراءات التخمينية لحساسات المعالج وكارت الشاشة، ويتحقق من حالة مضاد الفيروسات الفعلية (`productState`) ورموز خروج أوامر النظام، ويربط تصدير `JSON` ومؤشر الصيانة الدورية وشارات مخاطر بدء التشغيل في الواجهة مع التوافق مع مجلدات OneDrive السحابية واجتياز **167** اختبار `xUnit`.

## Build, Test & Publish from Source

Requires the **.NET 8 Desktop SDK** on Windows:

```powershell
dotnet restore PCMan.sln
dotnet build PCMan.sln --no-restore -c Release
dotnet test PCMan.sln --no-build -c Release
.\Scripts\Publish-To-Desktop.ps1 -Version "2.31.0" -DualRelease -OutputDirectory ".\publish"
```

> By default, `Publish-To-Desktop.ps1` does **not** overwrite `PCMan.csproj` (pass `-UpdateProjectVersion` only if you intentionally want to bump `.csproj` versions).

See [ARCHITECTURE.md](ARCHITECTURE.md) for MVVM structure and safety guardrails, [RELEASES.md](RELEASES.md) for the 32-release history, [CHANGELOG.md](CHANGELOG.md) for detailed release notes, and [LICENSE](LICENSE) for MIT licensing.

---

## Author, Portfolio & Bilingual Summary (نبذة عربية)

Built and maintained by **Abdelrahman Abouzed** — [GitHub `@abdelrahmanabuzed-onepice`](https://github.com/abdelrahmanabuzed-onepice) • [PCMan Portfolio Hub](https://abdelrahmanabuzed-onepice.github.io/#pcman) • [PCMan Linux Edition](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux) • [Windows Forensics Toolkit](https://github.com/abdelrahmanabuzed-onepice/windows-forensics-toolkit).

**بالعربية:** تطبيق **PCMan Cryo Pro** لمراقبة حرارة المعالج وكارت الشاشة والرامات وإدارة الطاقة والتبريد وفحص الأمان وبرامج بدء التشغيل على **Windows (.NET 8 WPF-UI)** مع إصدار مخصص لأنظمة **Linux (Avalonia UI)** عبر مستودع `PCMan.Linux`، مع حماية كاملة من روابط المجلدات (`Junctions`) وتنقية السجلات والتقارير تلقائياً.
