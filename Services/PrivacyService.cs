using System.IO;
using System.Windows;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Cleans recent files, clipboard, thumbnail cache, and Windows Error Reporting dumps.
/// </summary>
public sealed class PrivacyService : IPrivacyService
{
    public int GetPrivacyCleanScore()
    {
        int recentCount = 0;
        try
        {
            string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            if (!string.IsNullOrWhiteSpace(recentDir) && Directory.Exists(recentDir))
            {
                recentCount = Directory.EnumerateFiles(recentDir, "*", new EnumerationOptions { IgnoreInaccessible = true }).Count();
            }
        }
        catch
        {
            recentCount = 0;
        }

        int penalty = Math.Min(60, recentCount * 2);
        return Math.Max(20, 100 - penalty);
    }

    public async Task<PrivacyCleanReport> CleanAllTracesAsync(CancellationToken cancellationToken = default)
    {
        bool clipCleared = false;
        if (Application.Current is not null)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    Clipboard.Clear();
                    clipCleared = true;
                }
                catch
                {
                    clipCleared = false;
                }
            });
        }

        return await Task.Run(() =>
        {
            long freedBytes = 0;

            string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            int recentCleared = CleanDir(recentDir, "*", ref freedBytes, cancellationToken);

            string explorerDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Explorer");
            int thumbsCleared = CleanDir(explorerDir, "thumbcache_*.db", ref freedBytes, cancellationToken);

            string werDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "WER");
            int werCleared = CleanDir(werDir, "*", ref freedBytes, cancellationToken);

            return new PrivacyCleanReport(recentCleared, thumbsCleared, werCleared, clipCleared, Math.Round(freedBytes / (1024.0 * 1024.0), 1));
        }, cancellationToken);
    }

    private static int CleanDir(string dir, string pattern, ref long freedBytes, CancellationToken ct)
    {
        if (!Directory.Exists(dir))
        {
            return 0;
        }

        int deleted = 0;
        foreach (string file in Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(file);
                long size = info.Length;
                info.Delete();
                freedBytes += size;
                deleted++;
            }
            catch
            {
                // Skip locked files.
            }
        }

        return deleted;
    }
}
