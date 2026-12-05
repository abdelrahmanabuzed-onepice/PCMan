using System.Diagnostics;
using System.IO;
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
        string raw = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? string.Empty;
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
            string raw = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? string.Empty;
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

            Environment.SetEnvironmentVariable("Path", string.Join(";", valid), EnvironmentVariableTarget.User);
            return $"Removed {removed} broken User PATH entr{(removed == 1 ? "y" : "ies")}.";
        }
        catch (Exception ex)
        {
            return $"Failed to clean User PATH: {ex.Message}";
        }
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
        if (string.IsNullOrWhiteSpace(taskName))
        {
            return "Invalid task name.";
        }

        string flag = enable ? "/enable" : "/disable";
        string safeName = taskName.Replace("\"", string.Empty);
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = $"/change /tn \"{safeName}\" {flag}",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            await p.WaitForExitAsync(cancellationToken);
            return p.ExitCode == 0
                ? $"Task '{safeName}' {(enable ? "enabled" : "disabled")}."
                : $"Could not modify '{safeName}' (exit code {p.ExitCode}).";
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

    private static string[] ParseCsvRow(string line)
    {
        var cols = new List<string>();
        bool inQuotes = false;
        var current = new System.Text.StringBuilder();

        foreach (char ch in line)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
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
