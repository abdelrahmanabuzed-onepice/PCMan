using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PCMan.Models;

namespace PCMan.Helpers;

/// <summary>
/// Pure parsing, log prompt sanitization, AI bundle formatting, and process-safety guardrail helpers.
/// </summary>
public static partial class DiagnosticLogHelper
{
    public static readonly IReadOnlySet<string> ProtectedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services",
        "lsass", "svchost", "dwm", "explorer", "fontdrvhost", "sihost", "PCMan"
    };

    public static readonly IReadOnlySet<string> NonWindowsBloatTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "OneDrive", "Teams", "ms-teams", "Spotify", "Discord", "Telegram", "WhatsApp",
        "AdobeIPCBroker", "CCXProcess", "Creative Cloud", "AdobeUpdateService",
        "GoogleUpdate", "MicrosoftEdgeUpdate", "steamwebhelper", "EpicWebHelper",
        "YourPhone", "PhoneExperienceHost", "Widgets", "WidgetService", "GameBar",
        "Cortana", "opera", "brave", "chrome", "msedge", "firefox"
    };

    public static readonly IReadOnlySet<string> HeavyAiAndDevTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "llama-server", "LM Studio", "ollama", "ollama app", "Manus", "Antigravity", "language_server"
    };

    [GeneratedRegex(@"GUID:\s*([0-9a-fA-F-]{36})\s*\(([^)]+)\)(\s*\*)?")]
    private static partial Regex PowerPlanRegex();

    [GeneratedRegex(@"--port\s+(\d+)")]
    private static partial Regex PortRegex();

    [GeneratedRegex(@"--threads\s+(\d+)")]
    private static partial Regex ThreadsRegex();

    [GeneratedRegex(@"--fit-ctx\s+(\d+)|--ctx-size\s+(\d+)|-c\s+(\d+)")]
    private static partial Regex CtxRegex();

    [GeneratedRegex(@"--api-key(?:\s+|=)(\S+)")]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamPathRegex();

    [GeneratedRegex("\"appid\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamAppIdRegex();

    [GeneratedRegex("\"name\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamNameRegex();

    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamInstallDirRegex();

    [GeneratedRegex(@"TCP\s+\S+:(\d+)\s+\S+\s+LISTENING\s+(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex NetstatLineRegex();

    [GeneratedRegex(@"([A-Za-z]:[\\/]+Users[\\/]+)(?!(?:Public|Default(?:\s+User)?|All Users|<USER>|\[REDACTED-USER\])(?:[\\/]|$))([^\\/:*?""<>|\r\n\s';]+)", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"(/home/)(?!(?:<USER>|linuxbrew|\[REDACTED-USER\])(?:/|$))([^/\r\n\s""';<>]+)")]
    private static partial Regex LinuxUserPathRegex();

    [GeneratedRegex(@"(?i)(\b(?:proxy-authorization|authorization|x-goog-api-key|x-api-key|api-key)[""']?\s*:\s*[""']?(?:(?:bearer|basic|token)\s+)?|\bbearer\s+|\b(?:basic|token)\s+(?=(?-i:[A-Za-z0-9._\-~+/=]*(?:[\d_\-~+/=]|[a-z][A-Z]|[A-Z]{2,}[a-z0-9])|[A-Za-z0-9]{12,})))(?!(?:bearer|basic|token)\s+\[REDACTED\b)(?!\[REDACTED\b)([^\s,;""']+)")]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)((?:--|\b)(?:api[_-]?key|password|passwd|pwd|client[_-]?secret|secret[_-]?key|secret|x-goog-api-key|auth[_-]?token|access[_-]?token|refresh[_-]?token|token)[""']?\s*[:=]\s*[""']?)(?!\[REDACTED\b)([^\s,;""']+)")]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"([A-Za-z0-9+.-]+://)([^:\s/@]+)(?::([^@\s/]*))?@")]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"\b(?:sk-(?:ant-|proj-|live-|test-)?[A-Za-z0-9_-]{12,}|gsk_[A-Za-z0-9_-]{12,}|pplx-[A-Za-z0-9_-]{12,}|nvapi-[A-Za-z0-9_-]{12,}|csk-[A-Za-z0-9_-]{12,}|AQ\.[A-Za-z0-9_-]{12,}|SG\.[A-Za-z0-9._-]{12,}|hf_[A-Za-z0-9_-]{12,}|github_pat_[A-Za-z0-9_]{12,}|gh[pousr]_[A-Za-z0-9_-]{12,}|xox[baprs]-[A-Za-z0-9-]{10,}|AIza[0-9A-Za-z_-]{16,}|AKIA[0-9A-Z]{16})\b")]
    private static partial Regex TokenPrefixRegex();

    [GeneratedRegex(@"\[([0-9A-Fa-f:.]{2,45})\]")]
    private static partial Regex BracketedIpv6Regex();

    [GeneratedRegex(@"(?<![A-Za-z0-9:.])((?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f:.]{0,15})(?![A-Za-z0-9:.])")]
    private static partial Regex BareIpv6Regex();

    [GeneratedRegex(@"(?<![A-Za-z0-9._-])\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b(?![A-Za-z0-9._-])")]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"(?:^|[\s(\[,;])(?:v|ver|version|build|kernel|bios|driver|release)\s*[:=#-]?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionPrefixRegex();

    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]")]
    private static partial Regex ControlCharRegex();

    private static string NormalizeProcessName(string processName)
    {
        string trimmed = processName.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    public static bool IsProtectedProcess(string? processName)
        => string.IsNullOrWhiteSpace(processName) || ProtectedProcesses.Contains(NormalizeProcessName(processName));

    public static bool IsProtectedProcess(string? processName, int pid, int currentProcessId)
        => pid <= 4 || pid == currentProcessId || IsProtectedProcess(processName);

    public static bool IsSafeBloatTarget(
        string? processName,
        string? executablePath,
        bool includeAiAndHeavyApps,
        string? windowsDirectory)
    {
        if (string.IsNullOrWhiteSpace(processName) || IsProtectedProcess(processName))
        {
            return false;
        }

        string normalizedName = NormalizeProcessName(processName);
        bool isTarget = NonWindowsBloatTargets.Contains(normalizedName) ||
                        (includeAiAndHeavyApps && HeavyAiAndDevTargets.Contains(normalizedName));
        if (!isTarget)
        {
            return false;
        }

        // Fail closed if the executable path cannot be verified outside Windows system directories.
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(windowsDirectory))
        {
            if (IsInsideDirectory(executablePath, Path.Combine(windowsDirectory, "System32")) ||
                IsInsideDirectory(executablePath, Path.Combine(windowsDirectory, "SysWOW64")))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsInsideDirectory(string candidatePath, string directoryPath)
    {
        try
        {
            string normalizedCandidate = Path.GetFullPath(candidatePath.Replace('/', Path.DirectorySeparatorChar));
            string normalizedDir = Path.GetFullPath(directoryPath.Replace('/', Path.DirectorySeparatorChar))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return normalizedCandidate.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true; // Fail closed on malformed paths.
        }
    }

    public static string SanitizeLogText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string text = input.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        text = ControlCharRegex().Replace(text, string.Empty);
        text = WindowsUserPathRegex().Replace(text, "$1<USER>");
        text = LinuxUserPathRegex().Replace(text, "$1<USER>");
        text = UrlUserInfoRegex().Replace(text, "$1[REDACTED]@");
        text = ApiKeyRegex().Replace(text, "--api-key [REDACTED]");
        text = BearerTokenRegex().Replace(text, "$1[REDACTED]");
        text = TokenPrefixRegex().Replace(text, "[REDACTED]");
        text = KeyValueSecretRegex().Replace(text, "$1[REDACTED]");
        text = BracketedIpv6Regex().Replace(text, match =>
        {
            if (!IPAddress.TryParse(match.Groups[1].Value, out IPAddress? addr)) return match.Value;
            return IsLocalIpAddress(addr) ? match.Value : "[REDACTED-IP]";
        });
        text = BareIpv6Regex().Replace(text, match =>
        {
            if (!IPAddress.TryParse(match.Groups[1].Value, out IPAddress? addr)) return match.Value;
            return IsLocalIpAddress(addr) ? match.Value : "[REDACTED-IP]";
        });
        text = Ipv4Regex().Replace(text, match =>
        {
            string ip = match.Value;
            if (ip == "0.0.0.0" || (IPAddress.TryParse(ip, out IPAddress? parsedV4) && IsLocalIpAddress(parsedV4)))
            {
                return ip;
            }

            string prefix = text[..match.Index];
            if (VersionPrefixRegex().IsMatch(prefix))
            {
                return ip;
            }

            return "[REDACTED-IP]";
        });

        return text.Trim();
    }

    private static bool IsLocalIpAddress(IPAddress ip)
    {
        if (ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Any))
        {
            return true;
        }
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || b[0] == 127
                || (b[0] == 169 && b[1] == 254);
        }
        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
            return false;
        if (ip.IsIPv4MappedToIPv6)
            return IsLocalIpAddress(ip.MapToIPv4());
        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal)
            return true;
        byte[] bytes = ip.GetAddressBytes();
        return (bytes[0] & 0xFE) == 0xFC;
    }

    public static string BuildAiDiagnosticPrompt(
        SystemSpecs specs,
        HardwareSnapshot snap,
        IEnumerable<SystemEventItem>? events,
        int maxEvents = 20)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Analyze my Windows PC issue using the hardware & Windows Event Log below:");
        string osVersionSafe = ControlCharRegex().Replace(specs.OsVersion ?? string.Empty, string.Empty).Trim();
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"OS: {SanitizeLogText(specs.OsName)} ({osVersionSafe}, {SanitizeLogText(specs.Architecture)})"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"CPU: {SanitizeLogText(snap.CpuName)} | Load: {snap.CpuLoadPercent}% | Temp: {snap.CpuTempCelsius}C | Clock: {snap.CpuClockMhz} MHz"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"GPU: {SanitizeLogText(snap.GpuName)} | Load: {snap.GpuLoadPercent}% | VRAM: {snap.GpuVramUsedMb}/{snap.GpuVramTotalMb} MB"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"RAM: {snap.RamUsedGb}/{snap.RamTotalGb} GB ({snap.RamLoadPercent}%)"));
        sb.AppendLine();
        sb.AppendLine("--- Recent Windows System Errors ---");

        int count = 0;
        if (events is not null)
        {
            foreach (SystemEventItem item in events.Take(Math.Max(0, maxEvents)))
            {
                string src = SanitizeLogText(item.Source);
                string msg = SanitizeLogText(item.Message);
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"[{item.TimeCreated:yyyy-MM-dd HH:mm:ss}] {src}: {msg}"));
                count++;
            }
        }

        if (count == 0)
        {
            sb.AppendLine("(No recent critical/error events found.)");
        }

        return sb.ToString();
    }

    public static IReadOnlyList<PowerPlanInfo> ParsePowerPlans(string? powerCfgOutput)
    {
        if (string.IsNullOrWhiteSpace(powerCfgOutput))
        {
            return Array.Empty<PowerPlanInfo>();
        }

        var plans = new List<PowerPlanInfo>();
        foreach (Match match in PowerPlanRegex().Matches(powerCfgOutput))
        {
            string guid = match.Groups[1].Value;
            string name = match.Groups[2].Value.Trim();
            bool isActive = !string.IsNullOrWhiteSpace(match.Groups[3].Value);
            plans.Add(new PowerPlanInfo(guid, name, isActive));
        }

        return plans;
    }

    public static LocalLlmProcessInfo ParseLlmCommandLine(int pid, string name, string? commandLine, double memMb)
    {
        string cmd = commandLine ?? string.Empty;
        int port = 11434;
        var pm = PortRegex().Match(cmd);
        if (pm.Success && int.TryParse(pm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPort))
        {
            port = parsedPort;
        }

        var tm = ThreadsRegex().Match(cmd);
        string threads = tm.Success ? tm.Groups[1].Value : "auto";
        var cm = CtxRegex().Match(cmd);
        string ctx = cm.Success ? (cm.Groups[1].Value + cm.Groups[2].Value + cm.Groups[3].Value) : "default";
        bool hasMlock = cmd.Contains("mlock", StringComparison.OrdinalIgnoreCase);

        string flags = $"Port {port} • Threads: {threads} • Ctx: {ctx}" + (hasMlock ? " • mlock ON" : string.Empty);
        return new LocalLlmProcessInfo(pid, name, port, memMb, flags, hasMlock);
    }

    public static string? ExtractApiKeyFromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var match = ApiKeyRegex().Match(commandLine);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static IReadOnlyList<string> ParseSteamLibraryPaths(string? vdfContent)
    {
        if (string.IsNullOrWhiteSpace(vdfContent))
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (Match match in SteamPathRegex().Matches(vdfContent))
        {
            string folder = match.Groups[1].Value.Replace(@"\\", @"\");
            if (!string.IsNullOrWhiteSpace(folder))
            {
                list.Add(folder);
            }
        }

        return list;
    }

    public static GameEntry? ParseSteamAppManifest(string? acfContent, string steamAppsFolder)
    {
        if (string.IsNullOrWhiteSpace(acfContent))
        {
            return null;
        }

        string appId = SteamAppIdRegex().Match(acfContent).Groups[1].Value;
        string name = SteamNameRegex().Match(acfContent).Groups[1].Value;
        string installDir = SteamInstallDirRegex().Match(acfContent).Groups[1].Value;

        if (string.IsNullOrWhiteSpace(name) ||
            name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string fullInstallPath = Path.Combine(steamAppsFolder, "common", installDir);
        string launchUri = string.IsNullOrWhiteSpace(appId) ? fullInstallPath : $"steam://rungameid/{appId}";
        return new GameEntry(name, "Steam", fullInstallPath, launchUri);
    }

    public static GameEntry? ParseEpicManifestJson(string? jsonContent)
    {
        if (string.IsNullOrWhiteSpace(jsonContent))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonContent);
            var root = doc.RootElement;

            string? displayName = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() : null;
            string? installLoc = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() : null;
            string? launchExe = root.TryGetProperty("LaunchExecutable", out var le) ? le.GetString() : null;

            if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(installLoc))
            {
                return null;
            }

            string target = !string.IsNullOrWhiteSpace(launchExe)
                ? Path.Combine(installLoc, launchExe)
                : installLoc;

            return new GameEntry(displayName, "Epic Games", installLoc, target);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static int? FindListeningPidForPort(string? netstatOutput, int targetPort)
    {
        if (string.IsNullOrWhiteSpace(netstatOutput) || targetPort <= 0)
        {
            return null;
        }

        foreach (Match m in NetstatLineRegex().Matches(netstatOutput))
        {
            if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int foundPort) &&
                foundPort == targetPort &&
                int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) &&
                pid > 4)
            {
                return pid;
            }
        }

        return null;
    }
}
