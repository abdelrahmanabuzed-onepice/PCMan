# Changelog — PCMan Cryo Pro (Windows WPF-UI)

All notable changes to the Windows `.NET 8 WPF-UI` edition of **PCMan Cryo Pro** are documented here.

## [v2.31.0] — 2026-12-20

### What Was Fixed in v2.31.0 / ما تم حله

#### Security & Filesystem Integrity / الأمان وسلامة الملفات
- **NTFS Junction & Symlink Traversal Blocking (`P0-1`, `P0-4`)**: Replaced recursive directory enumeration in `%TEMP%`, `C:\Windows\Temp`, browser/app cache cleaners, and Downloads duplicate cleanup with `DiagnosticLogHelper.EnumerateFilesNoReparseFollow` and containment + reparse checks in `TryDeleteFileCore`, preventing elevated deletion outside target directories.
- **OneDrive Cloud-Folder Compatibility (`P2-1`)**: Updated `HasSymlinkOrJunctionInPath` to distinguish Windows cloud-placeholder tags (`IO_REPARSE_TAG_CLOUD*` / `0x80000021`) from junctions (`0xA0000003`) and symlinks (`0xA000000C`) so Desktop HTML/JSON/Markdown exports succeed on OneDrive-synced Windows profiles while failing closed on links/junctions.
- **Elevated Launch & PATH Backup Guards (`P0-4`)**: Added `https://github.com` scheme/host validation before opening release URLs, blocked LOLBins (`rundll32`, `regsvr32`, `certutil`, `bitsadmin`, etc.) and script extensions in `TryParseUninstallCommand`, enforced Epic manifest path containment + `.exe` check, validated `GameLibraryService.LaunchGame` targets, and mandated verified `%LocalAppData%\PCMan\Backups\user-path.<timestamp>.bak` before modifying User `PATH`.
- **Working-Set Trim & Critical Process Protection**: Added `lsass`, `csrss`, `dwm`, `winlogon`, `MsMpEng`, `SearchHost`, and the active foreground window PID to `ShouldSkipWorkingSetTrim` and `IsProtectedProcess`, plus a 5-minute cooldown and `+0.5 GB` re-arm headroom on Auto-RAM Watchdog.

#### Power Cap, Profiles & Honest Operational Status / إدارة الطاقة ودقة النتائج
- **Automatic AC/DC Processor Baseline Capture & Restore (`P0-3`, `P2-2`)**: Captured pre-existing `powercfg /qh` AC/DC processor limits before applying caps and restored them automatically on Thermal Guard cooldown (`6 °C` hysteresis), Thermal Guard toggle-off, Game exit, and application exit (`App.OnExit`).
- **Exact Profile Application & Command Exit Verification (`P0-3`)**: Implemented `SetProcessorStateRangeAsync` so **Turbo Max** (`100–100%`) and custom profiles apply their exact CPU bounds rather than hardcoding `85–100%`. Verified exit codes and drained stdout/stderr with timeouts across `powercfg /import + /setactive`, `netsh`, `ipconfig`, `sc.exe`, and `PreFlightService`.
- **Honest Security Audit & Toggle Reporting (`P0-2`)**: Stopped returning hardcoded `"Windows Security"` on WMI failure, inspected `AntiVirusProduct.productState` (`0x1000` active bit), failed closed on unreadable UAC/Firewall keys, and surfaced real errors from Pro Tools / Game Mode registry toggles.

#### Telemetry Attribution & UI Wiring / دقة الحساسات وتوصيل الواجهة
- **No Guessed Sensor Metrics**: Separated `Chassis Zone` (`LOC`/`EXT`) from `GPU Core` temperature (`N/A` when absent), stopped using battery discharge as CPU package power, restricted ACPI CPU fallback to explicit CPU zones, dropped fabricated `RAM/2` shared GPU totals, and started the header health badge at `HEALTH --/100` and `CRYO PRO • ADMIN` / `CRYO PRO • STANDARD`.
- **UI & Packaging Polish (`P1-2`, `P1-3`, `P2-3`)**: Wired **JSON Export**, **Auto Maintenance (0–120 min)** slider, Startup `RiskLevel`/`RiskReason` badges, aged driver `>2Y` indicators, dynamic turbine `ThermalBadgeColor`, and `CommonStartup` scanning. Fixed IPv6 loopback (`::1`) vs link-local (`fe80::`) port scope classification, made `Publish-To-Desktop.ps1` non-mutating by default with `-OutputDirectory`, removed unused `Assets/hero_bg.png` (`2.10 MB`), and expanded the automated xUnit suite to **167 tests**.

**ملخص بالعربية:** يغلق الإصدار **v2.31.0** ثغرات تتبع الروابط (`Junctions/Symlinks`) أثناء التنظيف مع التوافق مع مجلدات OneDrive السحابية، ويحفظ ويستعيد إعدادات طاقة المعالج الأصلية تلقائياً عند التبريد أو إغلاق الألعاب أو إغلاق التطبيق، ويلغي أي قراءات تخمينية لحساسات المعالج وكارت الشاشة، ويتحقق من حالة مضاد الفيروسات الفعلية (`productState`) ورموز خروج أوامر النظام، مع ربط تصدير `JSON` ومؤشر الصيانة الدورية وشارات مخاطر بدء التشغيل في الواجهة واجتياز **167** اختبار `xUnit` بنجاح.

## [v2.30.0] — 2026-12-18
- Added thread-safe, culture-invariant live CSV telemetry recorder (`TelemetryRecorderService`) and Dashboard recording controls.

## [v2.29.0] — 2026-12-15
- Consolidated Wave 1–6 features, 4 live designer themes, `Ctrl+K` command palette, `MiniHudWindow`, and DualRelease packaging (`Lite` + `Standalone`).
