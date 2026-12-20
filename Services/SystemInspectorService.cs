using System.Diagnostics;
using System.IO;
using System.Management;
using System.Security.Cryptography;
using Microsoft.Win32;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Provides SMART/NVMe disk health, signed driver audits, installed app inventory, and Downloads duplicate/installer detection.
/// </summary>
public sealed class SystemInspectorService : ISystemInspectorService
{
    private static readonly HashSet<string> KeyDriverClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Display", "Net", "MEDIA", "DiskDrive", "Bluetooth"
    };

    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".iso", ".msix"
    };

    public Task<IReadOnlyList<DiskSmartHealthItem>> GetDiskSmartHealthAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<DiskSmartHealthItem>>(() =>
        {
            var list = new List<DiskSmartHealthItem>();
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    @"root\Microsoft\Windows\Storage",
                    "SELECT FriendlyName, MediaType, HealthStatus, OperationalStatus FROM MSFT_PhysicalDisk");

                foreach (ManagementBaseObject obj in searcher.Get())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string name = obj["FriendlyName"]?.ToString()?.Trim() ?? "Physical Disk";
                    ushort mediaCode = Convert.ToUInt16(obj["MediaType"] ?? 0);
                    string media = mediaCode switch
                    {
                        3 => "HDD",
                        4 => "SSD / NVMe",
                        5 => "SCM",
                        _ => "Storage"
                    };

                    ushort healthCode = Convert.ToUInt16(obj["HealthStatus"] ?? 0);
                    string health = healthCode switch
                    {
                        0 => "Healthy",
                        1 => "Warning",
                        2 => "Unhealthy",
                        _ => "Unknown"
                    };

                    string op = "OK";
                    if (obj["OperationalStatus"] is ushort[] ops && ops.Length > 0)
                    {
                        op = ops[0] == 2 ? "OK" : $"Code {ops[0]}";
                    }

                    list.Add(new DiskSmartHealthItem(name, media, health, op));
                }
            }
            catch
            {
                // Fallback to Win32_DiskDrive
                try
                {
                    using var fallback = new ManagementObjectSearcher("SELECT Model, Status FROM Win32_DiskDrive");
                    foreach (ManagementBaseObject obj in fallback.Get())
                    {
                        string model = obj["Model"]?.ToString()?.Trim() ?? "Disk";
                        string status = obj["Status"]?.ToString()?.Trim() ?? "OK";
                        list.Add(new DiskSmartHealthItem(model, "Disk", status == "OK" ? "Healthy" : status, status));
                    }
                }
                catch { }
            }

            return list;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<DriverAuditItem>> GetKeyDriversAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<DriverAuditItem>>(() =>
        {
            var list = new List<DriverAuditItem>();
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceName, DeviceClass, DriverVersion, DriverDate FROM Win32_PnPSignedDriver");

                DateTime cutoff = DateTime.UtcNow.AddYears(-2);
                foreach (ManagementBaseObject obj in searcher.Get())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string devClass = obj["DeviceClass"]?.ToString() ?? string.Empty;
                    string devName = obj["DeviceName"]?.ToString()?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(devName) || !KeyDriverClasses.Contains(devClass))
                    {
                        continue;
                    }

                    string version = obj["DriverVersion"]?.ToString() ?? "Unknown";
                    string rawDate = obj["DriverDate"]?.ToString() ?? string.Empty;
                    string dateDisp = "Unknown";
                    bool aged = false;

                    if (rawDate.Length >= 8 &&
                        int.TryParse(rawDate[..4], out int y) &&
                        int.TryParse(rawDate[4..6], out int m) &&
                        int.TryParse(rawDate[6..8], out int d))
                    {
                        try
                        {
                            var dt = new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Utc);
                            dateDisp = dt.ToString("yyyy-MM-dd");
                            aged = dt < cutoff;
                        }
                        catch { }
                    }

                    list.Add(new DriverAuditItem(devName, devClass, version, dateDisp, aged));
                }
            }
            catch { }

            return list
                .DistinctBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(x => x.IsAged)
                .ThenBy(x => x.DeviceClass)
                .Take(25)
                .ToList();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<InstalledAppItem>>(() =>
        {
            var list = new List<InstalledAppItem>();
            ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", list, cancellationToken);
            ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", list, cancellationToken);
            ReadUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", list, cancellationToken);

            return list
                .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(a => a.SizeMb)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .Take(40)
                .ToList();
        }, cancellationToken);
    }

    public bool TryLaunchUninstaller(InstalledAppItem app, out string message)
    {
        if (!TryParseUninstallCommand(app.UninstallCommand, out string fileName, out string arguments))
        {
            message = $"No safe uninstaller command registered for {app.Name}.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true
            });
            message = $"Launched uninstaller for {app.Name}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Failed to launch uninstaller: {ex.Message}";
            return false;
        }
    }

    public static bool TryParseUninstallCommand(string? command, out string fileName, out string arguments)
    {
        fileName = string.Empty;
        arguments = string.Empty;
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        string trimmed = command.Trim();
        if (trimmed.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            return false;
        }

        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote <= 1)
            {
                return false;
            }

            fileName = trimmed[1..endQuote].Trim();
            arguments = trimmed[(endQuote + 1)..].Trim();
        }
        else
        {
            int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                int afterExe = exeIdx + 4;
                if (afterExe == trimmed.Length || char.IsWhiteSpace(trimmed[afterExe]))
                {
                    fileName = trimmed[..afterExe].Trim();
                    arguments = trimmed[afterExe..].Trim();
                }
            }

            if (string.IsNullOrEmpty(fileName))
            {
                int firstSpace = trimmed.IndexOf(' ');
                if (firstSpace < 0)
                {
                    fileName = trimmed;
                }
                else
                {
                    fileName = trimmed[..firstSpace].Trim();
                    arguments = trimmed[(firstSpace + 1)..].Trim();
                }
            }
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string exeName = Path.GetFileName(fileName);
        string ext = Path.GetExtension(exeName);
        if (exeName.Equals("cmd", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("powershell", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("pwsh", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("wscript", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("wscript.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("cscript", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("cscript.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("mshta", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("mshta.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("rundll32", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("regsvr32", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("regsvr32.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("certutil", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("certutil.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("bitsadmin", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("bitsadmin.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("forfiles", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("forfiles.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("pcalua", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("pcalua.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("bash", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("bash.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("sh", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("sh.exe", StringComparison.OrdinalIgnoreCase))
        {
            fileName = string.Empty;
            arguments = string.Empty;
            return false;
        }

        if (!(ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
              ext.Equals(".msi", StringComparison.OrdinalIgnoreCase) ||
              exeName.Equals("msiexec", StringComparison.OrdinalIgnoreCase)))
        {
            fileName = string.Empty;
            arguments = string.Empty;
            return false;
        }

        if (fileName.IndexOfAny(['&', '|', ';', '<', '>', '`']) >= 0)
        {
            fileName = string.Empty;
            arguments = string.Empty;
            return false;
        }

        return true;
    }

    public Task<IReadOnlyList<DuplicateOrStaleFileItem>> ScanDownloadsCleanupAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<DuplicateOrStaleFileItem>>(() =>
        {
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (!Directory.Exists(downloads) || DiagnosticLogHelper.HasSymlinkOrJunctionInPath(downloads))
            {
                return Array.Empty<DuplicateOrStaleFileItem>();
            }

            var results = new List<DuplicateOrStaleFileItem>();
            var files = new List<FileInfo>();
            var opts = new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false };

            foreach (string path in Directory.EnumerateFiles(downloads, "*", opts))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var fi = new FileInfo(path);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.LinkTarget is not null)
                    {
                        continue;
                    }
                    if (fi.Length >= 1024 * 1024) // >= 1 MB
                    {
                        files.Add(fi);
                    }
                }
                catch { }
            }

            // 1. Stale installers (> 30 days)
            DateTime staleCutoff = DateTime.UtcNow.AddDays(-30);
            foreach (FileInfo fi in files)
            {
                if (InstallerExtensions.Contains(fi.Extension) && fi.LastWriteTimeUtc < staleCutoff)
                {
                    results.Add(new DuplicateOrStaleFileItem(
                        fi.Name, fi.FullName, Math.Round(fi.Length / (1024.0 * 1024.0), 1), "Old Installer (>30d)"));
                }
            }

            // 2. Exact Duplicate files (same size -> verify SHA-256)
            foreach (var sizeGroup in files.GroupBy(f => f.Length).Where(g => g.Count() > 1))
            {
                var hashes = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (FileInfo fi in sizeGroup.OrderBy(f => f.CreationTimeUtc))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        string hash = ComputeQuickSha256(fi.FullName);
                        if (hashes.TryGetValue(hash, out FileInfo? original))
                        {
                            results.Add(new DuplicateOrStaleFileItem(
                                fi.Name, fi.FullName, Math.Round(fi.Length / (1024.0 * 1024.0), 1), $"Duplicate of {original.Name}"));
                        }
                        else
                        {
                            hashes[hash] = fi;
                        }
                    }
                    catch { }
                }
            }

            return results
                .DistinctBy(r => r.FullPath, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(r => r.SizeMb)
                .Take(25)
                .ToList();
        }, cancellationToken);
    }

    public bool TryDeleteFile(string fullPath, out string message)
        => TryDeleteFileCore(fullPath, allowedRootDirectory: null, out message);

    internal static bool TryDeleteFileCore(string? fullPath, string? allowedRootDirectory, out string message)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || fullPath.Any(char.IsControl))
        {
            message = "Invalid file path.";
            return false;
        }

        try
        {
            string defaultDownloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string root = string.IsNullOrWhiteSpace(allowedRootDirectory) ? defaultDownloads : allowedRootDirectory;
            string normalizedRoot = Path.GetFullPath(root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string normalizedTarget = Path.GetFullPath(fullPath);

            if (!normalizedTarget.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                message = "Deletion refused: target is outside the allowed Downloads directory.";
                return false;
            }

            if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(normalizedTarget))
            {
                message = "Deletion refused: unsafe symlink or junction path.";
                return false;
            }

            var fi = new FileInfo(normalizedTarget);
            if (!fi.Exists)
            {
                message = "File already removed.";
                return false;
            }

            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.LinkTarget is not null)
            {
                message = "Deletion refused: target is a reparse point.";
                return false;
            }

            fi.Delete();
            message = $"Deleted {fi.Name}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Could not delete file: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
            return false;
        }
    }

    private static string ComputeQuickSha256(string path)
    {
        using FileStream fs = File.OpenRead(path);
        byte[] hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash);
    }

    private static void ReadUninstallKey(RegistryKey root, string subKeyPath, List<InstalledAppItem> list, CancellationToken ct)
    {
        try
        {
            using RegistryKey? key = root.OpenSubKey(subKeyPath);
            if (key is null) return;

            foreach (string subName in key.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using RegistryKey? appKey = key.OpenSubKey(subName);
                    string? name = appKey?.GetValue("DisplayName")?.ToString()?.Trim();
                    string? uninstall = appKey?.GetValue("UninstallString")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(uninstall)) continue;

                    string pub = appKey?.GetValue("Publisher")?.ToString()?.Trim() ?? "Unknown";
                    string ver = appKey?.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "-";
                    double sizeMb = 0;
                    if (appKey?.GetValue("EstimatedSize") is int kb && kb > 0)
                    {
                        sizeMb = Math.Round(kb / 1024.0, 1);
                    }

                    list.Add(new InstalledAppItem(name, pub, ver, sizeMb, uninstall));
                }
                catch { }
            }
        }
        catch { }
    }
}
