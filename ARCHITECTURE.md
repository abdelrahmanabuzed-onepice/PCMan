# PCMan Architecture (Windows WPF — v2.31.0)

> Companion Linux Avalonia edition: **[PCMan.Linux](https://github.com/abdelrahmanabuzed-onepice/PCMan.Linux)** (`v2.31.0`)

## 1. Solution & MVVM Structure

`PCMan.sln` separates UI, presentation state, OS/hardware integration, pure deterministic domain logic, and automated tests:

```
PCMan/
├── App.xaml / App.xaml.cs          # Composition root & singleton service/ViewModel registry
├── MainWindow.xaml(.cs)            # WPF-UI FluentWindow shell, Mini HUD (Ctrl+M), Pin (Ctrl+T), Command Palette (Ctrl+K)
├── app.manifest                    # UAC requireAdministrator + PerMonitorV2 DPI manifest
├── Models/                         # Immutable record types (HardwareSnapshot, AppSettings, Wave3–6 models, ...)
├── Interfaces/                     # Service contracts (IHardwareMonitorService, IAutoPilotServices, IWave3Services, ...)
├── Services/                       # Windows WMI / LibreHardwareMonitor / Win32 / Registry / HTTP implementations
│   ├── SettingsService.cs          # JSON settings persistence (%LocalAppData%\PCMan\settings.json) with bounds clamping
│   ├── ActivityLogService.cs       # Thread-safe audit log (%LocalAppData%\PCMan\Logs\activity.log)
│   ├── GameDetectorService.cs      # Running PC game detector for Auto-Game Boost & restore
│   ├── GamingTweaksService.cs      # Game DVR, 1:1 Raw Mouse, Network Throttling & HAGS status
│   ├── SecurityAuditService.cs     # UAC, Firewall, Antivirus, Pending Reboot & SMBv1 posture scorer
│   ├── BrowserCacheService.cs      # Safe cache-only cleaner (Chrome, Edge, Brave, Discord, Steam, VS Code)
│   ├── SystemInspectorService.cs   # Disk SMART/NVMe, signed drivers audit, installed apps & Downloads duplicate/installer scan
│   ├── PowerUserService.cs         # User PATH validator/cleaner, 3rd-party scheduled tasks & admin/UEFI launchers
│   └── UpdateService.cs            # GitHub Releases SemVer checker & Before-vs-After OptimizationDiffSummary
├── Helpers/                        # Pure, OS-independent calculation, parsing, theme & log-sanitization helpers
│   ├── SystemMetricsHelper.cs      # Health score, thermal status, RAM/disk/battery/benchmark formulas
│   ├── DiagnosticLogHelper.cs      # Process safety guardrails, AI prompt sanitization, manifest/CLI parsers
│   ├── SparklineHelper.cs          # Rolling 40-sample sparkline coordinates, session stats & turbine speed/color ratios
│   └── ThemeHelper.cs              # Live 4-preset deep-dark designer theme switcher
├── ViewModels/                     # CommunityToolkit.Mvvm ObservableObjects + RelayCommands
├── Views/                          # WPF-UI Pages (DynamicResource themed) + MiniHudWindow.xaml(.cs)
└── PCMan.Tests/                    # xUnit test suite (net8.0-windows, 167 tests) covering pure logic, Wave features, ViewModels & v2.31.0 close-out guards
```

### MVVM Wiring
- **ViewModels** (`DashboardViewModel`, `PerformanceViewModel`, `AiStudioViewModel`, `DiagnosticsViewModel`, `NetworkViewModel`, `SystemHubViewModel`, `GamesViewModel`, `ProToolsViewModel`, `ItSpecsViewModel`) depend only on `Interfaces/*`, never directly on concrete WMI/Win32 APIs.
- **Polling, Auto-Pilot & Watchdogs**: `DashboardViewModel` polls `IHardwareMonitorService.GetSnapshot()` on a configurable `DispatcherTimer` (`1000–10000 ms`, default `1500 ms`), updates 40-sample sparklines, session Min/Avg/Peak telemetry, `GlobalHealthScore` (`25–100`), `ThermalBadge` (`COOL` / `WARM` / `HOT`), and dynamic fan turbine speed/glow. It enforces configurable Thermal Guard (`65–95 °C`, default `82 °C`), Auto-RAM Watchdog (`0.5–8.0 GB`, default `1.5 GB`), Auto-Game Boost (`IGameDetectorService`), optional periodic maintenance, persistent `IActivityLogService` auditing, and `UpdateService` SemVer + optimization diff summaries.
- **Testability**: Pure math, formatting, parsing, sanitization, sparkline/theme logic, and safety rules live in `PCMan.Helpers` / pure static service methods, and ViewModels are tested in isolation with in-memory interface stubs in `PCMan.Tests` without physical sensors or UAC elevation.

---

## 2. Windows Telemetry Fallback Chain (`HardwareMonitorService`)

Modern Windows systems frequently block kernel-level ring-0 drivers (HVCI / Memory Integrity / antivirus policies). `HardwareMonitorService` therefore uses a two-layer fallback chain:

1. **Layer 1 — `LibreHardwareMonitorLib` (`Computer`)**
   - Reads CPU package/Tctl/Tdie temperatures, core clocks, package power, SuperIO/motherboard fan RPM, GPU load/temp/dedicated VRAM, and memory load.
2. **Layer 2 — Universal Windows Fallbacks (WMI + Performance Counters)**
   - **CPU Clock Fallback**: `PerformanceCounter("Processor Information", "% Processor Performance", "_Total")` scaled against `Win32_Processor.MaxClockSpeed`.
   - **Thermal Zones**: `Win32_PerfFormattedData_Counters_ThermalZoneInformation` (Kelvin converted to Celsius via `SystemMetricsHelper.ConvertAcpiKelvinToCelsius` with `10–115 °C` sanity bounds), routing explicit `CPU` zones to CPU temperature and `LOC`/`GFX`/`EXT` zones to `Chassis Zone` telemetry (never masquerading as GPU core temperature).
   - **Static Specs & Shared GPU Memory**: `Win32_Processor`, `Win32_ComputerSystem`, `Win32_VideoController`, and `GPU Adapter Memory` (`Shared Usage`) performance counters (`Shared Total` reported as `N/A` unless measured).

On Linux (`PCMan.Linux`), telemetry instead reads `/etc/os-release`, `/proc/stat`, `/proc/cpuinfo`, `/proc/meminfo`, `/sys/class/hwmon` (`k10temp`, `coretemp`, `zenpower`, `fan*_input`), `/sys/class/thermal/thermal_zone*`, `nvidia-smi`, and `/sys/class/drm/card*/device` (see `PCMan.Linux/ARCHITECTURE.md`).

---

## 3. Safety Guardrails

- **UAC Elevation Manifest (`app.manifest`)**: Requests `requireAdministrator` so `LibreHardwareMonitorLib`, WMI `root\HP\InstrumentedBIOS`, `powercfg`, and Event Log reads function reliably without silent partial failures.
- **Protected Process Whitelist (`DiagnosticLogHelper.ProtectedProcesses` & PID Guard)**: Prevents `PerformanceService`, `OptimizationService`, and `ProToolsService.KillProcessOnPortAsync` from terminating or altering priority on critical Windows/session processes (`System`, `Idle`, `Registry`, `smss`, `csrss`, `wininit`, `services`, `lsass`, `svchost`, `dwm`, `explorer`, `fontdrvhost`, `sihost`, `PCMan`), system PIDs (`pid <= 4`), or `Environment.ProcessId` (even if the binary is renamed), and blocks `ProcessPriorityClass.RealTime`.
- **`System32` / `SysWOW64` Executable Path Guard (`DiagnosticLogHelper.IsSafeBloatTarget`)**: Normalizes paths via `Path.GetFullPath`, fails closed when executable path is missing/inaccessible, and blocks targets inside `%WINDIR%\System32` or `%WINDIR%\SysWOW64`. Heavy AI/dev runtimes (`ollama`, `llama-server`, `LM Studio`, etc.) are excluded unless explicitly opted in.
- **CPU Cap Clamping**: `ClampCpuCapPercent` restricts processor state caps to `50%–100%` to prevent system starvation.
- **AI Log Prompt & Audit Sanitization (`DiagnosticLogHelper.SanitizeLogText`)**: Strips control characters and redacts Windows/Linux user profile paths (`C:\Users\<USER>`, `/home/<USER>`), URL userinfo (`scheme://user:pass@host` -> `scheme://[REDACTED]@host`), `--api-key` flags, `Bearer` tokens, key-value secrets (`password=`, `token=`, `secret=`), and non-loopback IPv4 addresses (`[REDACTED-IP]`, while preserving version-prefixed quadruples like `Kernel 6.8.0.45` and OS build versions) before copying diagnostic bundles to the clipboard or exporting Markdown audit reports to disk.
- **Uninstaller & Scheduled Task Argument Safety**: `SystemInspectorService.TryParseUninstallCommand` parses quoted/unquoted `.exe`/`.msi` paths, rejects shell interpreters and LOLBins (`cmd.exe`, `powershell`, `rundll32`, `regsvr32`, `.bat`, `.vbs`, etc.), and `PowerUserService.SetScheduledTaskEnabledAsync` passes task names via `ProcessStartInfo.ArgumentList` while backing up `%LocalAppData%\PCMan\Backups\user-path.<timestamp>.bak` before modifying User `PATH`.
- **Non-Reparse File Guards & Power Baseline Restoration**: `EnumerateFilesNoReparseFollow` and `HasSymlinkOrJunctionInPath` block NTFS junctions and symlinks across temp/browser/Downloads cleaners while permitting Windows OneDrive cloud-placeholder folders (`IO_REPARSE_TAG_CLOUD*`), and `OptimizationService` restores pre-existing AC/DC processor limits on thermal cooldown, game exit, and `App.OnExit`.
