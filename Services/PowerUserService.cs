using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements PATH validation/cleanup, third-party scheduled task control, and Windows admin launchers.
/// </summary>
public sealed class PowerUserService : IPowerUserService
{
    public IReadOnlyList<PathEntryItem> InspectUserPath()
    {
        string raw = ReadRawUserPath();
        var items = new List<PathEntryItem>();

        foreach (string part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string expanded = Environment.ExpandEnvironmentVariables(part);
            bool exists = Directory.Exists(expanded);
            items.Add(new PathEntryItem(part, exists, exists ? "Valid" : "Missing / Broken"));
        }

        return items.OrderBy(i => i.Exists).ThenBy(i => i.DirectoryPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string CleanBrokenUserPathEntries()
    {
        try
        {
            string raw = ReadRawUserPath();
            var parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var valid = new List<string>();
            int removed = 0;

            foreach (string part in parts.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Directory.Exists(Environment.ExpandEnvironmentVariables(part)))
                {
                    valid.Add(part);
                }
                else
                {
                    removed++;
                }
            }

            if (removed == 0)
            {
                return "User PATH is already clean (0 broken entries).";
            }

            string joined = string.Join(";", valid);
            if (joined.Contains('%', StringComparison.Ordinal))
            {
                using RegistryKey? envKey = Registry.CurrentUser.OpenSubKey("Environment", writable: true);
                if (envKey is not null)
                {
                    envKey.SetValue("Path", joined, RegistryValueKind.ExpandString);
                }
                else
                {
                    Environment.SetEnvironmentVariable("Path", joined, EnvironmentVariableTarget.User);
                }
            }
            else
            {
                Environment.SetEnvironmentVariable("Path", joined, EnvironmentVariableTarget.User);
            }

            return $"Removed {removed} broken User PATH entr{(removed == 1 ? "y" : "ies")}.";
        }
        catch (Exception ex)
        {
            return $"Failed to clean User PATH: {ex.Message}";
        }
    }

    private static string ReadRawUserPath()
    {
        try
        {
            using RegistryKey? envKey = Registry.CurrentUser.OpenSubKey("Environment");
            object? val = envKey?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (val is string s)
            {
                return s;
            }
        }
        catch
        {
            // Fallback below.
        }

        return Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? string.Empty;
    }

    public async Task<IReadOnlyList<ScheduledTaskItem>> GetThirdPartyScheduledTasksAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<ScheduledTaskItem>();
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = "/query /fo csv /nh",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            string output = await p.StandardOutput.ReadToEndAsync(cancellationToken);
            await p.WaitForExitAsync(cancellationToken);

            foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cols = ParseCsvRow(line.Trim());
                if (cols.Length < 3) continue;

                string name = cols[0];
                string nextRun = cols[1];
                string status = cols[2];

                if (string.IsNullOrWhiteSpace(name) ||
                    name.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                list.Add(new ScheduledTaskItem(name, status, nextRun));
            }
        }
        catch
        {
            // Ignore schtasks access restrictions.
        }

        return list.DistinctBy(t => t.TaskName, StringComparer.OrdinalIgnoreCase).Take(25).ToList();
    }

    public async Task<string> SetScheduledTaskEnabledAsync(string taskName, bool enable, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(taskName) || taskName.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            return "Invalid task name.";
        }

        string flag = enable ? "/enable" : "/disable";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/change");
            psi.ArgumentList.Add("/tn");
            psi.ArgumentList.Add(taskName);
            psi.ArgumentList.Add(flag);

            using var p = new Process { StartInfo = psi };
            p.Start();
            string stderr = await p.StandardError.ReadToEndAsync(cancellationToken);
            await p.WaitForExitAsync(cancellationToken);
            if (p.ExitCode == 0)
            {
                return $"Task '{taskName}' {(enable ? "enabled" : "disabled")}.";
            }

            string errDetail = string.IsNullOrWhiteSpace(stderr) ? $"exit code {p.ExitCode}" : stderr.Trim();
            return $"Could not modify '{taskName}' ({errDetail}).";
        }
        catch (Exception ex)
        {
            return $"Task update failed: {ex.Message}";
        }
    }

    public string LaunchSystemTool(string toolKey)
    {
        try
        {
            switch (toolKey)
            {
                case "taskmgr":
                    Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
                    return "Opened Task Manager.";
                case "resmon":
                    Process.Start(new ProcessStartInfo("resmon.exe") { UseShellExecute = true });
                    return "Opened Resource Monitor.";
                case "devmgmt":
                    Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });
                    return "Opened Device Manager.";
                case "eventvwr":
                    Process.Start(new ProcessStartInfo("eventvwr.msc") { UseShellExecute = true });
                    return "Opened Event Viewer.";
                case "lock":
                    Process.Start(new ProcessStartInfo("rundll32.exe", "user32.dll,LockWorkStation") { UseShellExecute = false });
                    return "Workstation locked.";
                case "uefi":
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/r /fw /t 5") { UseShellExecute = false, CreateNoWindow = true });
                    return "Rebooting to UEFI/BIOS firmware in 5 seconds...";
                default:
                    return $"Unknown tool: {toolKey}";
            }
        }
        catch (Exception ex)
        {
            return $"Failed to launch {toolKey}: {ex.Message}";
        }
    }

    public static string[] ParseCsvRow(string line)
    {
        var cols = new List<string>();
        bool inQuotes = false;
        var current = new System.Text.StringBuilder();

        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                cols.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        cols.Add(current.ToString().Trim());
        return cols.ToArray();
    }
}
