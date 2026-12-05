using System.Management;
using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Performs read-only Windows defensive security checks (UAC, Firewall, Antivirus, Pending Reboot).
/// </summary>
public sealed class SecurityAuditService : ISecurityAuditService
{
    public Task<SecurityAuditReport> RunAuditAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checks = new List<SecurityCheckItem>();

            // 1. UAC Status
            bool uacEnabled = ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1) == 1;
            checks.Add(new SecurityCheckItem("User Account Control (UAC)", uacEnabled ? "Enabled" : "Disabled", uacEnabled));

            // 2. Windows Firewall Profiles
            bool fwDomain = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile", "EnableFirewall", 1) == 1;
            bool fwPrivate = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile", "EnableFirewall", 1) == 1;
            bool fwPublic = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile", "EnableFirewall", 1) == 1;
            bool fwAll = fwDomain && fwPrivate && fwPublic;
            checks.Add(new SecurityCheckItem("Windows Firewall", fwAll ? "All Profiles Active" : "One or more profiles OFF", fwAll));

            // 3. Antivirus Registered (SecurityCenter2)
            string avName = DetectRegisteredAntivirus();
            bool avOk = !string.IsNullOrWhiteSpace(avName);
            checks.Add(new SecurityCheckItem("Antivirus / Defender", avOk ? avName : "None Detected", avOk));

            // 4. Pending Windows Reboot
            bool pendingReboot = CheckPendingReboot();
            checks.Add(new SecurityCheckItem("System Reboot State", pendingReboot ? "Reboot Pending (Updates)" : "Clean (No Pending Reboot)", !pendingReboot));

            // 5. SMBv1 Disabled Check
            int smb1 = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0);
            bool smbSafe = smb1 == 0;
            checks.Add(new SecurityCheckItem("Legacy SMBv1 Protocol", smbSafe ? "Disabled (Safe)" : "Enabled (Legacy Risk)", smbSafe));

            int passed = checks.Count(c => c.IsHealthy);
            int score = (int)Math.Round((passed / (double)checks.Count) * 100.0);
            string summary = $"Security Score: {score}/100 ({passed}/{checks.Count} checks healthy)";
            return new SecurityAuditReport(score, summary, checks);
        }, cancellationToken);
    }

    private static string DetectRegisteredAntivirus()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct");
            var names = new List<string>();
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                string? name = obj["displayName"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }

            return string.Join(", ", names.Distinct());
        }
        catch
        {
            return "Windows Security";
        }
    }

    private static bool CheckPendingReboot()
    {
        try
        {
            using RegistryKey? cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (cbs is not null) return true;
            using RegistryKey? wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            return wu is not null;
        }
        catch
        {
            return false;
        }
    }

    private static int ReadDword(RegistryKey root, string subKey, string name, int fallback)
    {
        try
        {
            using RegistryKey? k = root.OpenSubKey(subKey);
            object? v = k?.GetValue(name);
            return v is int i ? i : fallback;
        }
        catch
        {
            return fallback;
        }
    }
}
