using System.IO;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Safely cleans ONLY cache directories (never cookies, logins, or user profiles) for major browsers &amp; desktop apps.
/// </summary>
public sealed class BrowserCacheService : IBrowserCacheService
{
    public Task<IReadOnlyList<AppCacheCleanItem>> CleanAppCachesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<AppCacheCleanItem>>(() =>
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var targets = new (string App, string[] Dirs)[]
            {
                ("Google Chrome", [
                    Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Cache", "Cache_Data"),
                    Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Code Cache")
                ]),
                ("Microsoft Edge", [
                    Path.Combine(local, "Microsoft", "Edge", "User Data", "Default", "Cache", "Cache_Data"),
                    Path.Combine(local, "Microsoft", "Edge", "User Data", "Default", "Code Cache")
                ]),
                ("Brave Browser", [
                    Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Cache", "Cache_Data")
                ]),
                ("Discord", [
                    Path.Combine(roaming, "discord", "Cache", "Cache_Data"),
                    Path.Combine(roaming, "discord", "Code Cache")
                ]),
                ("Steam Web Cache", [
                    Path.Combine(local, "Steam", "htmlcache", "Cache")
                ]),
                ("VS Code Cache", [
                    Path.Combine(roaming, "Code", "Cache", "Cache_Data"),
                    Path.Combine(roaming, "Code", "CachedData")
                ])
            };

            var results = new List<AppCacheCleanItem>();
            var enumOpts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };

            foreach (var (appName, dirs) in targets)
            {
                int filesDeleted = 0;
                long bytesFreed = 0;

                foreach (string dir in dirs.Where(Directory.Exists))
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*", enumOpts))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var info = new FileInfo(file);
                            long len = info.Length;
                            info.Delete();
                            bytesFreed += len;
                            filesDeleted++;
                        }
                        catch
                        {
                            // Skip locked files when browser is open.
                        }
                    }
                }

                results.Add(new AppCacheCleanItem(appName, filesDeleted, Math.Round(bytesFreed / (1024.0 * 1024.0), 1)));
            }

            return results;
        }, cancellationToken);
    }
}
