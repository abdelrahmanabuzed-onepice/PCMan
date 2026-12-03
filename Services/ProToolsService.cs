using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements Windows service control, shell/theme toggles, port killer, and SHA-256 verification.
/// </summary>
public sealed partial class ProToolsService : IProToolsService
{
    private static readonly (string Name, string Display)[] ManagedServiceNames =
    [
        ("DiagTrack", "Connected User Experiences & Telemetry"),
        ("MapsBroker", "Downloaded Maps Manager"),
        ("SysMain", "SysMain (Superfetch)"),
        ("WSearch", "Windows Search"),
        ("Spooler", "Print Spooler")
    ];

    [GeneratedRegex(@"TCP\s+\S+:(\d+)\s+\S+\s+LISTENING\s+(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex NetstatLineRegex();

    public IReadOnlyList<WindowsServiceItem> GetManagedServices()
    {
        var list = new List<WindowsServiceItem>();
        foreach (var (name, display) in ManagedServiceNames)
        {
            string status = QueryServiceStatus(name);
            list.Add(new WindowsServiceItem(name, display, status));
        }

        return list;
    }

    public bool TryToggleService(string serviceName, out string message)
    {
        string current = QueryServiceStatus(serviceName);
        string verb = current.Equals("RUNNING", StringComparison.OrdinalIgnoreCase) ? "stop" : "start";
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"{verb} \"{serviceName}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            p?.WaitForExit(5000);
            message = $"Sent '{verb}' to {serviceName}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Service control failed: {ex.Message}";
            return false;
        }
    }

    public void ToggleDarkMode(bool dark)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            int val = dark ? 0 : 1;
            key?.SetValue("AppsUseLightTheme", val, RegistryValueKind.DWord);
            key?.SetValue("SystemUsesLightTheme", val, RegistryValueKind.DWord);
        }
        catch
        {
            // Ignore registry write failures (e.g., policy restrictions).
        }
    }

    public void ToggleFileExtensions(bool show)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            key?.SetValue("HideFileExt", show ? 0 : 1, RegistryValueKind.DWord);
        }
        catch
        {
            // Ignore registry write failures.
        }
    }

    public void RestartExplorer()
    {
        foreach (Process p in Process.GetProcessesByName("explorer"))
        {
            try
            {
                p.Kill();
            }
            catch
            {
                // Ignore.
            }
            finally
            {
                p.Dispose();
            }
        }

        try
        {
            Process.Start("explorer.exe");
        }
        catch
        {
            // Ignore shell restart failures.
        }
    }

    public async Task<string> KillProcessOnPortAsync(int port, CancellationToken cancellationToken = default)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "netstat.exe",
                    Arguments = "-ano -p tcp",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            string output = await p.StandardOutput.ReadToEndAsync(cancellationToken);
            await p.WaitForExitAsync(cancellationToken);

            foreach (Match m in NetstatLineRegex().Matches(output))
            {
                if (int.TryParse(m.Groups[1].Value, out int foundPort) && foundPort == port &&
                    int.TryParse(m.Groups[2].Value, out int pid) && pid > 4)
                {
                    try
                    {
                        using Process target = Process.GetProcessById(pid);
                        string name = target.ProcessName;
                        target.Kill(true);
                        return $"Killed {name} (PID {pid}) listening on port {port}.";
                    }
                    catch (Exception ex)
                    {
                        return $"Could not kill PID {pid} on port {port}: {ex.Message}";
                    }
                }
            }

            return $"No listening process found on port {port}.";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return $"Failed to inspect port {port}: {ex.Message}";
        }
    }

    public async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
        {
            return "File not found.";
        }

        try
        {
            await using FileStream stream = File.OpenRead(filePath);
            byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
            return Convert.ToHexString(hash);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return $"Hash failed: {ex.Message}";
        }
    }

    public string ReadHostsFile()
    {
        try
        {
            string hosts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
            return File.Exists(hosts) ? File.ReadAllText(hosts) : "hosts file not found.";
        }
        catch (Exception ex)
        {
            return $"Unable to read hosts file: {ex.Message}";
        }
    }

    private static string QueryServiceStatus(string name)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = $"query \"{name}\"",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);
            if (output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase)) return "RUNNING";
            if (output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase)) return "STOPPED";
            return "UNKNOWN";
        }
        catch
        {
            return "UNKNOWN";
        }
    }
}
