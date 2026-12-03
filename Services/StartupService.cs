using System.IO;
using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Manages Windows Registry Run keys and Startup folder autorun entries.
/// </summary>
public sealed class StartupService : IStartupService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public IReadOnlyList<StartupEntryItem> GetStartupEntries()
    {
        var list = new List<StartupEntryItem>();
        ReadRegistryRun(Registry.CurrentUser, "HKCU", list);
        ReadRegistryRun(Registry.LocalMachine, "HKLM", list);

        try
        {
            string startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (!string.IsNullOrWhiteSpace(startupDir) && Directory.Exists(startupDir))
            {
                foreach (string file in Directory.EnumerateFiles(startupDir))
                {
                    list.Add(new StartupEntryItem(Path.GetFileName(file), file, "Startup Folder", true));
                }
            }
        }
        catch
        {
            // Ignore inaccessible Startup folder.
        }

        return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool RemoveStartupEntry(StartupEntryItem entry)
    {
        try
        {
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

            if (entry.Location == "Startup Folder" && File.Exists(entry.Command))
            {
                File.Delete(entry.Command);
                return true;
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

    private static void ReadRegistryRun(RegistryKey root, string label, List<StartupEntryItem> list)
    {
        try
        {
            using RegistryKey? key = root.OpenSubKey(RunSubKey);
            if (key is null)
            {
                return;
            }

            foreach (string name in key.GetValueNames())
            {
                string cmd = key.GetValue(name)?.ToString() ?? string.Empty;
                list.Add(new StartupEntryItem(name, cmd, label, true));
            }
        }
        catch
        {
            // Skip inaccessible hive.
        }
    }
}
