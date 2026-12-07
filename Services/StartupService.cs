using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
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
        @"(?i)(?:\bprocdump(?:64)?(?:\.exe)?\b[^\r\n]*\blsass\b|\brundll32(?:\.exe)?\b[^\r\n]*\bcomsvcs\.dll\b[^\r\n]*(?:\bminidump\b|#24)|\bsekurlsa::|\bmimikatz\b|\bpypykatz\b|\bnanodump\b|\breg(?:\.exe)?\s+save\s+hklm[\\/](?:sam|system|security)\b|\bntdsutil(?:\.exe)?\b[^\r\n]*\bifm\b|\bvssadmin(?:\.exe)?\s+create\s+shadow\b)",
        RegexOptions.Compiled);

    private static readonly Regex DefenderOrShadowTamperRe = new(
        @"(?i)(?:\bSet-MpPreference\s+[^\r\n]*-Disable(?:Realtime|Behavior|IOAV)Monitoring\b|\bAdd-MpPreference\s+[^\r\n]*-Exclusion(?:Path|Process)\b|\bvssadmin(?:\.exe)?\s+delete\s+shadows\b|\bwbadmin(?:\.exe)?\s+delete\s+catalog\b|\bbcdedit(?:\.exe)?\s+[^\r\n]*\brecoveryenabled\s+no\b|\bwevtutil(?:\.exe)?\s+(?:cl|clear-log)\b|\bClear-EventLog\b|\bnetsh(?:\.exe)?\s+advfirewall\s+set\s+[^\r\n]*\bstate\s+off\b)",
        RegexOptions.Compiled);

    private static readonly Regex WmiPersistenceRe = new(
        @"(?i)\b(?:__EventFilter|CommandLineEventConsumer|ActiveScriptEventConsumer|__FilterToConsumerBinding)\b",
        RegexOptions.Compiled);

    private static readonly Regex AmsiOrPhishingSchemeRe = new(
        @"(?i)(?:\b(?:amsiInitFailed|AmsiUtils|Set-ExecutionPolicy\s+Unrestricted)\b|(?:search-ms|ms-appinstaller|ms-msdt):)",
        RegexOptions.Compiled);

    private static readonly Regex RemoteUrlRe = new(
        @"(?i)https?://(?!127\.0\.0\.1|localhost)",
        RegexOptions.Compiled);

    public static (string RiskLevel, string RiskReason) EvaluateStartupRisk(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return ("Low", "Standard startup item");
        }

        if (EncodedPowerShellRe.IsMatch(command))
        {
            return ("High", "Encoded or hidden PowerShell execution");
        }

        if (CredentialDumpRe.IsMatch(command))
        {
            return ("High", "Credential dumping or sensitive registry hive extraction attempt");
        }

        if (DefenderOrShadowTamperRe.IsMatch(command))
        {
            return ("High", "Security defense or shadow-copy tampering attempt");
        }

        if (WmiPersistenceRe.IsMatch(command))
        {
            return ("High", "WMI event subscription persistence pattern");
        }

        if (AmsiOrPhishingSchemeRe.IsMatch(command))
        {
            return ("High", "Defense bypass or high-risk script/URI execution");
        }

        if (LolbinExecRe.IsMatch(command))
        {
            return ("High", "Living-off-the-land binary (LOLBin) startup invocation");
        }

        if (SuspiciousStagingPathRe.IsMatch(command))
        {
            return ("Medium", "Launches from temporary or shared public directory");
        }

        if (RemoteUrlRe.IsMatch(command))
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

        try
        {
            string startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (!string.IsNullOrWhiteSpace(startupDir) && Directory.Exists(startupDir))
            {
                foreach (string file in Directory.EnumerateFiles(startupDir))
                {
                    var (risk, reason) = EvaluateStartupRisk(file);
                    list.Add(new StartupEntryItem(Path.GetFileName(file), file, "Startup Folder", true, risk, reason));
                }
            }
        }
        catch
        {
            // Ignore inaccessible Startup folder.
        }

        return list
            .OrderBy(e => RiskSortRank(e.RiskLevel))
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool RemoveStartupEntry(StartupEntryItem entry)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                return false;
            }

            if (entry.Location == "HKCU")
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true);
                key?.DeleteValue(entry.Name, throwOnMissingValue: false);
                return true;
            }

            if (entry.Location == "HKLM")
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(RunSubKey, writable: true);
                key?.DeleteValue(entry.Name, throwOnMissingValue: false);
                return true;
            }

            if (entry.Location == "Startup Folder" && !string.IsNullOrWhiteSpace(entry.Command))
            {
                string startupDir = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Startup))
                    .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string fullTarget = Path.GetFullPath(entry.Command);
                if (fullTarget.StartsWith(startupDir, StringComparison.OrdinalIgnoreCase) && File.Exists(fullTarget))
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
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(executablePath))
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
