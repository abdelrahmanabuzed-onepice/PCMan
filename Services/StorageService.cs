using System.IO;
using System.Runtime.InteropServices;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Inspects drive capacities, cleans Recycle Bin and Update/Shader caches, and hunts large files.
/// </summary>
public sealed class StorageService : IStorageService
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    public IReadOnlyList<DriveHealthItem> GetDrives()
    {
        var list = new List<DriveHealthItem>();
        foreach (DriveInfo drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            double totalGb = Math.Round(drive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1);
            double freeGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
            double usedGb = Math.Round(totalGb - freeGb, 1);
            double pct = totalGb > 0 ? Math.Round((usedGb / totalGb) * 100.0, 1) : 0;

            list.Add(new DriveHealthItem(drive.Name, string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel, usedGb, totalGb, pct));
        }

        return list;
    }

    public bool EmptyRecycleBin()
    {
        try
        {
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
            return hr == 0;
        }
        catch
        {
            return false;
        }
    }

    public Task<IReadOnlyList<LargeFileItem>> FindLargeFilesAsync(int minSizeMb = 100, int maxResults = 15, CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<LargeFileItem>>(() =>
        {
            long minBytes = minSizeMb * 1024L * 1024L;
            string userRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var found = new List<LargeFileItem>();

            var scanDirs = new[]
            {
                Path.Combine(userRoot, "Downloads"),
                Path.Combine(userRoot, "Desktop"),
                Path.Combine(userRoot, "Documents"),
                Path.Combine(userRoot, "Videos")
            };

            foreach (string dir in scanDirs.Where(Directory.Exists))
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var info = new FileInfo(file);
                            if (info.Length >= minBytes)
                            {
                                found.Add(new LargeFileItem(info.Name, info.FullName, Math.Round(info.Length / (1024.0 * 1024.0), 1)));
                            }
                        }
                        catch
                        {
                            // Skip inaccessible file.
                        }
                    }
                }
                catch
                {
                    // Skip inaccessible directory.
                }
            }

            return found.OrderByDescending(f => f.SizeMb).Take(maxResults).ToList();
        }, cancellationToken);
    }

    public Task<(double FreedMb, int FilesDeleted)> CleanUpdateAndShaderCachesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            long freedBytes = 0;
            int count = 0;

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            var cacheDirs = new[]
            {
                Path.Combine(winDir, "SoftwareDistribution", "Download"),
                Path.Combine(winDir, "Prefetch"),
                Path.Combine(localApp, "D3DSCache"),
                Path.Combine(localApp, "AMD", "DxCache"),
                Path.Combine(localApp, "NVIDIA", "DXCache")
            };

            foreach (string dir in cacheDirs.Where(Directory.Exists))
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(file);
                        long len = info.Length;
                        info.Delete();
                        freedBytes += len;
                        count++;
                    }
                    catch
                    {
                        // Skip locked cache files.
                    }
                }
            }

            return (Math.Round(freedBytes / (1024.0 * 1024.0), 1), count);
        }, cancellationToken);
    }
}
