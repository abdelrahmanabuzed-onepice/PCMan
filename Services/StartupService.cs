using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Manages Windows Registry Run keys and Startup folder autorun entries
/// with built-in persistence / LOLBin risk evaluation.
/// </summary>
public sealed class StartupService : IStartupService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnceSubKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string Wow64RunSubKey = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";

    private static readonly Regex EncodedPowerShellRe = new(
        @"(?i)\b(?:powershell|pwsh)(?:\.exe)?\b.*(?:-(?:e|en|enc|encodedcommand)\b|-(?:w|windowstyle)\s+hidden\b|(?:executionpolicy|-ep)\s+bypass\b|\b(?:iex|invoke-expression|downloadstring|downloadfile)\b)",
        RegexOptions.Compiled);

    private static readonly Regex LolbinExecRe = new(
        @"(?i)(?:\b(?:mshta|certutil|bitsadmin|regsvr32|rundll32|wscript|cscript|forfiles|pcalua|installutil|odbcconf)(?:\.exe)?\b|\.hta\b)",
        RegexOptions.Compiled);

    private static readonly Regex SuspiciousStagingPathRe = new(
        @"(?i)(?:[\\/]Temp[\\/]|%TEMP%|[\\/]Users[\\/]Public[\\/]|[\\/]AppData[\\/]Local[\\/]Temp[\\/]|[\\/]ProgramData[\\/])",
        RegexOptions.Compiled);

    private static readonly Regex CredentialDumpRe = new(
        @"(?i)(?:\bprocdump(?:64)?(?:\.exe)?\b[^\r\n]*\blsass\b|\brundll32(?:\.exe)?\b[^\r\n]*\bcomsvcs\.dll\b[^\r\n]*(?:\bminidump\b|#24)|\bsekurlsa::|\bmimikatz\b|\bpypykatz\b|\bnanodump\b|\breg(?:\.exe)?\s+save\s+hklm[\\/](?:sam|system|security)\b|\breg(?:\.exe)?\s+add\s+[^\r\n]*Control\\Lsa[^\r\n]*\bRunAsPPL\b[^\r\n]*\/d\s+0\b|\breg(?:\.exe)?\s+add\s+[^\r\n]*SecurityProviders\\WDigest[^\r\n]*\bUseLogonCredential\b[^\r\n]*\/d\s+1\b|\bntdsutil(?:\.exe)?\b[^\r\n]*\bifm\b|\bvssadmin(?:\.exe)?\s+create\s+shadow\b)",
        RegexOptions.Compiled);

    private static readonly Regex DefenderOrShadowTamperRe = new(
        @"(?i)(?:\b(?:Set-MpPreference\s+[^\r\n]*-(?:Disable(?:RealtimeMonitoring|BehaviorMonitoring|IOAVProtection|ArchiveScanning|ScriptScanning)|PUAProtection\s+(?:0|Disabled)|EnableControlledFolderAccess\s+(?:0|Disabled))\b|\bAdd-MpPreference\s+[^\r\n]*-Exclusion(?:Path|Process|Extension)\b|\bStop-Service\s+(?:WinDefend|Sense|WdNisSvc|MpsSvc)\b|\btaskkill(?:\.exe)?\s+[^\r\n]*\/im\s+MsMpEng\.exe\b|\bvssadmin(?:\.exe)?\s+delete\s+shadows\b|\bwbadmin(?:\.exe)?\s+delete\s+catalog\b|\bbcdedit(?:\.exe)?\s+[^\r\n]*\brecoveryenabled\s+no\b|\bwevtutil(?:\.exe)?\s+(?:cl|clear-log)\b|\bClear-EventLog\b|\bnetsh(?:\.exe)?\s+advfirewall\s+set\s+[^\r\n]*\bstate\s+off\b)|reg(?:\.exe)?\s+add\s+[^\r\n]*Windows\s+Defender[^\r\n]*\b(?:Disable(?:RealtimeMonitoring|AntiSpyware)|(?:PUAProtection|EnableControlledFolderAccess)\b[^\r\n]*\/d\s+0)\b)",
        RegexOptions.Compiled);

    private static readonly Regex WmiPersistenceRe = new(
        @"(?i)\b(?:__EventFilter|CommandLineEventConsumer|ActiveScriptEventConsumer|__FilterToConsumerBinding)\b",
        RegexOptions.Compiled);

    private static readonly Regex AmsiOrPhishingSchemeRe = new(
        @"(?i)(?:\b(?:amsiInitFailed|AmsiUtils|Set-ExecutionPolicy\s+Unrestricted)\b|(?:search-ms|ms-appinstaller|ms-msdt|ms-cxh|ms-cxh-full|ms-officecmd|mhtml):|\bhh(?:\.exe)?\s+https?:)",
        RegexOptions.Compiled);

    private static readonly Regex EmptyQuoteObfRe = new(
        @"(?<=[A-Za-z0-9-])(?:''|"""")(?=[A-Za-z0-9-])",
        RegexOptions.Compiled);

    private static readonly Regex CaretEscapeRe = new(
        @"\^([A-Za-z0-9_.:/\\=-])",
        RegexOptions.Compiled);

    private static readonly Regex BacktickEscapeRe = new(
        @"`(.)",
        RegexOptions.Compiled);

    private static readonly Regex RemoteUrlRe = new(
        @"(?i)https?://(?!127\.0\.0\.1|localhost)",
        RegexOptions.Compiled);

    private static string DeobfuscateCommand(string command)
    {
        string normalized = EmptyQuoteObfRe.Replace(command, string.Empty);
        normalized = CaretEscapeRe.Replace(normalized, "$1");
        return BacktickEscapeRe.Replace(normalized, "$1");
    }

    private static bool MatchesAny(Regex pattern, string raw, string normalized)
        => pattern.IsMatch(raw) || (!string.Equals(raw, normalized, StringComparison.Ordinal) && pattern.IsMatch(normalized));

    public static (string RiskLevel, string RiskReason) EvaluateStartupRisk(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return ("Low", "Standard startup item");
        }

        string normalized = DeobfuscateCommand(command);

        if (MatchesAny(EncodedPowerShellRe, command, normalized))
        {
            return ("High", "Encoded or hidden PowerShell execution");
        }

        if (MatchesAny(CredentialDumpRe, command, normalized))
        {
            return ("High", "Credential dumping or sensitive registry hive extraction attempt");
        }

        if (MatchesAny(DefenderOrShadowTamperRe, command, normalized))
        {
            return ("High", "Security defense or shadow-copy tampering attempt");
        }

        if (MatchesAny(WmiPersistenceRe, command, normalized))
        {
            return ("High", "WMI event subscription persistence pattern");
        }

        if (MatchesAny(AmsiOrPhishingSchemeRe, command, normalized))
        {
            return ("High", "Defense bypass or high-risk script/URI execution");
        }

        if (MatchesAny(LolbinExecRe, command, normalized))
        {
            return ("High", "Living-off-the-land binary (LOLBin) startup invocation");
        }

        if (MatchesAny(SuspiciousStagingPathRe, command, normalized))
        {
            return ("Medium", "Launches from temporary or shared public directory");
        }

        if (MatchesAny(RemoteUrlRe, command, normalized))
        {
            return ("Medium", "Remote HTTP/HTTPS URL embedded in startup command");
        }

        return ("Low", "Standard startup item");
    }

    private static int RiskSortRank(string riskLevel) => riskLevel switch
    {
        "High" => 0,
        "Medium" => 1,
        _ => 2,
    };

    public IReadOnlyList<StartupEntryItem> GetStartupEntries()
    {
        var list = new List<StartupEntryItem>();
        ReadRegistryRun(Registry.CurrentUser, RunSubKey, "HKCU", list);
        ReadRegistryRun(Registry.CurrentUser, RunOnceSubKey, "HKCU RunOnce", list);
        ReadRegistryRun(Registry.LocalMachine, RunSubKey, "HKLM", list);
        ReadRegistryRun(Registry.LocalMachine, Wow64RunSubKey, "HKLM WOW64", list);

        ScanStartupFolder(Environment.SpecialFolder.Startup, "Startup Folder", list);
        ScanStartupFolder(Environment.SpecialFolder.CommonStartup, "Common Startup Folder", list);

        return list
            .OrderBy(e => RiskSortRank(e.RiskLevel))
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ScanStartupFolder(Environment.SpecialFolder folder, string label, List<StartupEntryItem> list)
    {
        try
        {
            string startupDir = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(startupDir) && Directory.Exists(startupDir) && !DiagnosticLogHelper.HasSymlinkOrJunctionInPath(startupDir))
            {
                foreach (string file in Directory.EnumerateFiles(startupDir))
                {
                    if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(file))
                    {
                        continue;
                    }
                    var (risk, reason) = EvaluateStartupRisk(file);
                    list.Add(new StartupEntryItem(Path.GetFileName(file), file, label, true, risk, reason));
                }
            }
        }
        catch
        {
            // Ignore inaccessible Startup folder.
        }
    }

    public bool RemoveStartupEntry(StartupEntryItem entry)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                return false;
            }

            (RegistryKey? hive, string? subKey) = entry.Location switch
            {
                "HKCU" => (Registry.CurrentUser, RunSubKey),
                "HKCU RunOnce" => (Registry.CurrentUser, RunOnceSubKey),
                "HKLM" => (Registry.LocalMachine, RunSubKey),
                "HKLM WOW64" => (Registry.LocalMachine, Wow64RunSubKey),
                _ => (null, null)
            };

            if (hive is not null && subKey is not null)
            {
                using RegistryKey? key = hive.OpenSubKey(subKey, writable: true);
                if (key is null)
                {
                    return false;
                }

                key.DeleteValue(entry.Name, throwOnMissingValue: false);
                return true;
            }

            if ((entry.Location == "Startup Folder" || entry.Location == "Common Startup Folder") &&
                !string.IsNullOrWhiteSpace(entry.Command))
            {
                Environment.SpecialFolder folder = entry.Location == "Common Startup Folder"
                    ? Environment.SpecialFolder.CommonStartup
                    : Environment.SpecialFolder.Startup;
                string startupDir = Path.GetFullPath(Environment.GetFolderPath(folder))
                    .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(startupDir))
                {
                    return false;
                }
                string fullTarget = Path.GetFullPath(entry.Command);
                if (fullTarget.StartsWith(startupDir, StringComparison.OrdinalIgnoreCase) &&
                    !DiagnosticLogHelper.HasSymlinkOrJunctionInPath(fullTarget) &&
                    File.Exists(fullTarget))
                {
                    File.Delete(fullTarget);
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    public bool AddStartupEntry(string name, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(executablePath) ||
            name.Any(char.IsControl) || executablePath.Any(char.IsControl))
        {
            return false;
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RunSubKey, writable: true);
            key?.SetValue(name.Trim(), $"\"{executablePath.Trim()}\"");
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    private static void ReadRegistryRun(RegistryKey root, string subKey, string label, List<StartupEntryItem> list)
    {
        try
        {
            using RegistryKey? key = root.OpenSubKey(subKey);
            if (key is null)
            {
                return;
            }

            foreach (string name in key.GetValueNames())
            {
                string cmd = key.GetValue(name)?.ToString() ?? string.Empty;
                var (risk, reason) = EvaluateStartupRisk(cmd);
                list.Add(new StartupEntryItem(name, cmd, label, true, risk, reason));
            }
        }
        catch
        {
            // Skip inaccessible hive.
        }
    }
}
