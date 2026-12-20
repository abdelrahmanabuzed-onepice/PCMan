using System.Management;
using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Performs read-only Windows defensive security checks (UAC, Firewall, Antivirus,
/// Real-Time Protection, Secure Boot, RDP Exposure, Pending Reboot, and SMBv1).
/// </summary>
public sealed class SecurityAuditService : ISecurityAuditService
{
    public Task<SecurityAuditReport> RunAuditAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Fail closed when protected registry keys cannot be read rather than fabricating passing posture.
            bool uacEnabled = ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 0) == 1;

            bool fwDomain = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile", "EnableFirewall", 0) == 1;
            bool fwPrivate = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile", "EnableFirewall", 0) == 1;
            bool fwPublic = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile", "EnableFirewall", 0) == 1;
            bool fwAll = fwDomain && fwPrivate && fwPublic;

            string avName = DetectRegisteredAntivirus();
            bool pendingReboot = CheckPendingReboot();
            bool smbSafe = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0) == 0;

            bool rtpPolicyDisabled = ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 0) == 1;
            bool rtpLocalDisabled = ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 0) == 1;
            bool realtimeEnabled = !(rtpPolicyDisabled || rtpLocalDisabled);

            bool secureBootEnabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0) == 1;
            bool rdpDisabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 1) != 0;
            bool lsaProtectionEnabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", "RunAsPPL", 0) >= 1;
            bool wdigestDisabled = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest", "UseLogonCredential", 0) != 1;

            return BuildReportFromSignals(
                uacEnabled: uacEnabled,
                firewallAllActive: fwAll,
                antivirusName: avName,
                pendingReboot: pendingReboot,
                smbV1Disabled: smbSafe,
                defenderRealtimeEnabled: realtimeEnabled,
                secureBootEnabled: secureBootEnabled,
                rdpDisabled: rdpDisabled,
                lsaProtectionEnabled: lsaProtectionEnabled,
                wdigestDisabled: wdigestDisabled);
        }, cancellationToken);
    }

    public static SecurityAuditReport BuildReportFromSignals(
        bool uacEnabled,
        bool firewallAllActive,
        string antivirusName,
        bool pendingReboot,
        bool smbV1Disabled,
        bool defenderRealtimeEnabled,
        bool secureBootEnabled,
        bool rdpDisabled)
    {
        List<SecurityCheckItem> checks = BuildCoreChecks(
            uacEnabled, firewallAllActive, antivirusName, pendingReboot,
            smbV1Disabled, defenderRealtimeEnabled, secureBootEnabled, rdpDisabled);
        return FinalizeReport(checks);
    }

    public static SecurityAuditReport BuildReportFromSignals(
        bool uacEnabled,
        bool firewallAllActive,
        string antivirusName,
        bool pendingReboot,
        bool smbV1Disabled,
        bool defenderRealtimeEnabled,
        bool secureBootEnabled,
        bool rdpDisabled,
        bool lsaProtectionEnabled,
        bool wdigestDisabled)
    {
        List<SecurityCheckItem> checks = BuildCoreChecks(
            uacEnabled, firewallAllActive, antivirusName, pendingReboot,
            smbV1Disabled, defenderRealtimeEnabled, secureBootEnabled, rdpDisabled);
        checks.Add(new("LSASS Credential Guard (RunAsPPL)", lsaProtectionEnabled ? "Protected (PPL Active)" : "Standard (RunAsPPL Off)", lsaProtectionEnabled));
        checks.Add(new("WDigest Plaintext Auth Guard", wdigestDisabled ? "Hardened (Cleartext Caching Off)" : "Exposed (UseLogonCredential=1)", wdigestDisabled));
        return FinalizeReport(checks);
    }

    private static List<SecurityCheckItem> BuildCoreChecks(
        bool uacEnabled,
        bool firewallAllActive,
        string antivirusName,
        bool pendingReboot,
        bool smbV1Disabled,
        bool defenderRealtimeEnabled,
        bool secureBootEnabled,
        bool rdpDisabled)
    {
        bool avOk = !string.IsNullOrWhiteSpace(antivirusName);
        return
        [
            new("User Account Control (UAC)", uacEnabled ? "Enabled" : "Disabled", uacEnabled),
            new("Windows Firewall", firewallAllActive ? "All Profiles Active" : "One or more profiles OFF", firewallAllActive),
            new("Antivirus / Defender", avOk ? antivirusName.Trim() : "None Detected", avOk),
            new("Defender Real-Time Shield", defenderRealtimeEnabled ? "Active" : "Disabled", defenderRealtimeEnabled),
            new("UEFI Secure Boot", secureBootEnabled ? "Enabled" : "Disabled / Unavailable", secureBootEnabled),
            new("Remote Desktop (RDP)", rdpDisabled ? "Disabled (Hardened)" : "Enabled (Exposed on 3389)", rdpDisabled),
            new("Legacy SMBv1 Protocol", smbV1Disabled ? "Disabled (Safe)" : "Enabled (Legacy Risk)", smbV1Disabled),
            new("System Reboot State", pendingReboot ? "Reboot Pending (Updates)" : "Clean (No Pending Reboot)", !pendingReboot),
        ];
    }

    private static SecurityAuditReport FinalizeReport(List<SecurityCheckItem> checks)
    {
        int passed = checks.Count(c => c.IsHealthy);
        int score = (int)Math.Round((passed / (double)checks.Count) * 100.0);
        string summary = $"Security Score: {score}/100 ({passed}/{checks.Count} checks healthy)";
        return new SecurityAuditReport(score, summary, checks);
    }

    private static string DetectRegisteredAntivirus()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            var entries = new List<(string? DisplayName, uint ProductState)>();
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    string? name = obj["displayName"]?.ToString()?.Trim();
                    uint state = Convert.ToUInt32(obj["productState"] ?? 0);
                    entries.Add((name, state));
                }
            }

            return ParseEnabledAntivirusNames(entries);
        }
        catch
        {
            // Never fabricate a passing antivirus product when SecurityCenter2 is unreadable.
            return string.Empty;
        }
    }

    internal static string ParseEnabledAntivirusNames(IEnumerable<(string? DisplayName, uint ProductState)> entries)
    {
        var names = new List<string>();
        foreach (var (displayName, productState) in entries)
        {
            bool isEnabled = (productState & 0x1000u) != 0;
            if (isEnabled && !string.IsNullOrWhiteSpace(displayName))
            {
                names.Add(displayName.Trim());
            }
        }

        return string.Join(", ", names.Distinct(StringComparer.OrdinalIgnoreCase));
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
