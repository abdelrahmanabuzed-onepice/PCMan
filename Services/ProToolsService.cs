using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements Windows service control, shell/theme toggles, port killer, and SHA-256 verification.
/// </summary>
public sealed class ProToolsService : IProToolsService
{
    private static readonly (string Name, string Display)[] ManagedServiceNames =
    [
        ("DiagTrack", "Connected User Experiences & Telemetry"),
        ("MapsBroker", "Downloaded Maps Manager"),
        ("SysMain", "SysMain (Superfetch)"),
        ("WSearch", "Windows Search"),
        ("Spooler", "Print Spooler")
    ];

    public IReadOnlyList<WindowsServiceItem> GetManagedServices()
        => ManagedServiceNames
            .AsParallel()
            .AsOrdered()
            .Select(svc => new WindowsServiceItem(svc.Name, svc.Display, QueryServiceStatus(svc.Name)))
            .ToList();

    public bool TryToggleService(string serviceName, out string message)
    {
        if (!IsValidServiceName(serviceName))
        {
            message = "Invalid Windows service identifier.";
            return false;
        }

        string safeName = serviceName.Trim();
        string current = QueryServiceStatus(safeName);
        string verb = current.Equals("RUNNING", StringComparison.OrdinalIgnoreCase) ? "stop" : "start";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ResolveSystemBinary("sc.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(verb);
            psi.ArgumentList.Add(safeName);

            using var p = Process.Start(psi);
            if (p is null)
            {
                message = $"Failed to launch sc.exe for {safeName}.";
                return false;
            }

            Task<string> outTask = p.StandardOutput.ReadToEndAsync();
            Task<string> errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                message = $"Service '{verb}' timed out for {safeName}.";
                return false;
            }

            string stdOut = outTask.GetAwaiter().GetResult();
            string stdErr = errTask.GetAwaiter().GetResult();
            if (p.ExitCode != 0)
            {
                string detail = !string.IsNullOrWhiteSpace(stdErr) ? stdErr.Trim()
                    : !string.IsNullOrWhiteSpace(stdOut) ? stdOut.Split('\n')[0].Trim()
                    : $"exit code {p.ExitCode}";
                message = DiagnosticLogHelper.SanitizeLogText($"Could not {verb} {safeName} ({detail}).");
                return false;
            }

            message = $"Sent '{verb}' to {safeName}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Service control failed: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
            return false;
        }
    }

    public void ToggleDarkMode(bool dark) => _ = TryToggleDarkMode(dark, out _);

    public bool TryToggleDarkMode(bool dark, out string message)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key is null)
            {
                message = "Could not open Windows Personalize registry key.";
                return false;
            }

            int val = dark ? 0 : 1;
            key.SetValue("AppsUseLightTheme", val, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", val, RegistryValueKind.DWord);
            message = dark ? "Windows Dark Mode enabled." : "Windows Light Mode enabled.";
            return true;
        }
        catch (Exception ex)
        {
            message = DiagnosticLogHelper.SanitizeLogText($"Could not update Dark Mode: {ex.Message}");
            return false;
        }
    }

    public void ToggleFileExtensions(bool show) => _ = TryToggleFileExtensions(show, out _);

    public bool TryToggleFileExtensions(bool show, out string message)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            if (key is null)
            {
                message = "Could not open Windows Explorer Advanced registry key.";
                return false;
            }

            key.SetValue("HideFileExt", show ? 0 : 1, RegistryValueKind.DWord);
            message = show ? "File extensions visible in Explorer." : "File extensions hidden in Explorer.";
            return true;
        }
        catch (Exception ex)
        {
            message = DiagnosticLogHelper.SanitizeLogText($"Could not update Explorer file extensions: {ex.Message}");
            return false;
        }
    }

    public void RestartExplorer() => _ = TryRestartExplorer(out _);

    public bool TryRestartExplorer(out string message)
    {
        foreach (Process p in Process.GetProcessesByName("explorer"))
        {
            try
            {
                p.Kill();
            }
            catch
            {
                // Best-effort close of existing Explorer instances.
            }
            finally
            {
                p.Dispose();
            }
        }

        try
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string explorerPath = string.IsNullOrWhiteSpace(winDir) ? "explorer.exe" : Path.Combine(winDir, "explorer.exe");
            using var started = Process.Start(new ProcessStartInfo(explorerPath) { UseShellExecute = false });
            if (started is null)
            {
                message = "Failed to restart Windows Explorer.";
                return false;
            }

            message = "Restarted Windows Explorer.";
            return true;
        }
        catch (Exception ex)
        {
            message = DiagnosticLogHelper.SanitizeLogText($"Failed to restart Windows Explorer: {ex.Message}");
            return false;
        }
    }

    public async Task<string> KillProcessOnPortAsync(int port, CancellationToken cancellationToken = default)
    {
        if (port is < 1 or > 65535)
        {
            return $"Invalid TCP port: {port}.";
        }

        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ResolveSystemBinary("netstat.exe"),
                    Arguments = "-ano -p tcp",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            string output = await p.StandardOutput.ReadToEndAsync(cancellationToken);
            await p.WaitForExitAsync(cancellationToken);

            int? pidValue = DiagnosticLogHelper.FindListeningPidForPort(output, port);
            if (pidValue is int pid)
            {
                try
                {
                    using Process target = Process.GetProcessById(pid);
                    string name = target.ProcessName;
                    if (DiagnosticLogHelper.IsProtectedProcess(name, pid, Environment.ProcessId))
                    {
                        return $"Protected process '{name}' (PID {pid}) on port {port} cannot be terminated.";
                    }

                    target.Kill(true);
                    return $"Killed {name} (PID {pid}) listening on port {port}.";
                }
                catch (Exception ex)
                {
                    return $"Could not kill PID {pid} on port {port}: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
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
            return $"Failed to inspect port {port}: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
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
            return $"Hash failed: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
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
            return $"Unable to read hosts file: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
        }
    }

    public static bool IsValidServiceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        string trimmed = name.Trim();
        if (trimmed.Length > 128)
        {
            return false;
        }

        foreach (char c in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveSystemBinary(string exe)
    {
        string sysDir = Environment.SystemDirectory;
        return string.IsNullOrWhiteSpace(sysDir) ? exe : Path.Combine(sysDir, exe);
    }

    private static string QueryServiceStatus(string name)
    {
        if (!IsValidServiceName(name))
        {
            return "UNKNOWN";
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ResolveSystemBinary("sc.exe"),
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("query");
            psi.ArgumentList.Add(name.Trim());

            using var p = new Process { StartInfo = psi };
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
