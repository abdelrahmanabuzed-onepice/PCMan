using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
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
        "lsass", "lsaiso", "svchost", "dwm", "explorer", "fontdrvhost", "sihost",
        "winlogon", "LogonUI", "taskhostw", "RuntimeBroker", "SearchHost",
        "StartMenuExperienceHost", "ShellExperienceHost", "MsMpEng", "NisSrv",
        "SecurityHealthService", "SecurityHealthSystray", "spoolsv", "WmiPrvSE",
        "audiodg", "conhost", "dllhost", "ctfmon", "PCMan"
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

    [GeneratedRegex(@"\b([0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12})\b")]
    private static partial Regex AnyGuidRegex();

    [GeneratedRegex(@"--port\s+(\d+)")]
    private static partial Regex PortRegex();

    [GeneratedRegex(@"--threads\s+(\d+)")]
    private static partial Regex ThreadsRegex();

    [GeneratedRegex(@"--fit-ctx\s+(\d+)|--ctx-size\s+(\d+)|-c\s+(\d+)")]
    private static partial Regex CtxRegex();

    [GeneratedRegex(@"--api-key(?:\s+|=)(?!\[REDACTED\b)([^\s&,;""'\}\])]+)")]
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

    [GeneratedRegex(@"([A-Za-z]:[\\/]+Users[\\/]+)(?!(?:Public|Default(?:\s+User)?|All Users|<USER>|\[REDACTED-USER\])(?:[\\/\]}""',;)\s]|$))([^\\/:*?""<>|\r\n\s';\]\}),]+)", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"(/home/)(?!(?:<USER>|linuxbrew|\[REDACTED-USER\])(?:/|$|[\]}""',;)\s]))([^/\r\n\s""';<>\]\}),]+)")]
    private static partial Regex LinuxUserPathRegex();

    [GeneratedRegex(@"(?i)(\b(?:proxy-authorization|authorization)[""']?\s*:\s*[""']?(?:(?:bearer|basic|token|apikey|api-key)\s+)?|(?<!-)\b(?:x-auth-token|x-csrf-token|x-xsrf-token|x-goog-api-key|x-api-key|api-key)[""']?\s*:\s*[""']?(?:(?:bearer|basic|token|apikey|api-key)\s+)?|(?<!-)\bbearer\s+|(?<=-)\bbearer\s+(?=(?-i:[A-Za-z0-9._\-~+/=]*(?:[\d_~+/=]|[a-z][A-Z]|[A-Z]{2,}[a-z0-9])|[A-Za-z0-9]{12,}))|(?<!-)\b(?:basic|token|apikey|api-key)\s+(?=(?-i:[A-Za-z0-9._\-~+/=]*(?:[\d_~+/=]|[a-z][A-Z]|[A-Z]{2,}[a-z0-9])|[A-Za-z0-9]{12,})))(?!(?:bearer|basic|token|apikey|api-key)\s+\[REDACTED\b)(?!\[REDACTED\b)([^\s&,;""'\}\])]+)")]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)((?:^|(?<=[\s(\[{,;""'=]))--?(?:api[_-]?key|password|passwd|pwd|client[_-]?secret|secret[_-]?key|private[_-]?key|secret|x-goog-api-key|x-auth-token|x-csrf-token|x?[_-]?csrftoken|x?[_-]?xsrf[_-]?token|auth[_-]?token|access[_-]?token|refresh[_-]?token|session[_-]?token|id[_-]?token|csrf[_-]?token|proxy[_-]?pass(?:word)?|smtp[_-]?pass(?:word)?|db[_-]?password|token|auth)(?:\s*=\s*|\s+)[""']?|(?<![A-Za-z0-9_-])(?:api[_-]?key|password|passwd|pwd|client[_-]?secret|secret[_-]?key|private[_-]?key|secret|x-goog-api-key|x-auth-token|x-csrf-token|x?[_-]?csrftoken|x?[_-]?xsrf[_-]?token|auth[_-]?token|access[_-]?token|refresh[_-]?token|session[_-]?token|id[_-]?token|csrf[_-]?token|proxy[_-]?pass(?:word)?|smtp[_-]?pass(?:word)?|db[_-]?password|token|auth)[""']?\s*[:=]\s*[""']?|(?<=-)(?<!\bnon-)\b(?:api[_-]?key|password|passwd|pwd|client[_-]?secret|secret[_-]?key|private[_-]?key|secret|x-goog-api-key|x-auth-token|x-csrf-token|x?[_-]?csrftoken|x?[_-]?xsrf[_-]?token|auth[_-]?token|access[_-]?token|refresh[_-]?token|session[_-]?token|id[_-]?token|csrf[_-]?token|proxy[_-]?pass(?:word)?|smtp[_-]?pass(?:word)?|db[_-]?password|token|auth)[""']?\s*[:=]\s*[""']?(?=(?-i:[^\s&,;""'\}\])]*(?:[\d_~+/=]|[a-z][A-Z]|[A-Z]{2,}[a-z0-9])|[A-Za-z0-9]{12,})))(?!\[REDACTED\b|(?:Bearer|Basic|Token|ApiKey|Api-Key)\s+\[REDACTED\b)([^\s&,;""'\}\])]+)")]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"([A-Za-z0-9+.-]+://)([^:\s/@]+)(?::([^@\s/]*))?@")]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"(?i)(nonnumeric port:\s*'?)((?!\[REDACTED\b)[^/'""@\s]+@)")]
    private static partial Regex NonnumericPortUserinfoRegex();

    [GeneratedRegex(@"\b(?:sk-(?:ant-|proj-|live-|test-)?[A-Za-z0-9_-]{12,}|gsk_[A-Za-z0-9_-]{12,}|pplx-[A-Za-z0-9_-]{12,}|nvapi-[A-Za-z0-9_-]{12,}|csk-[A-Za-z0-9_-]{12,}|AQ\.[A-Za-z0-9_-]{12,}|SG\.(?:[A-Za-z0-9_-]{12,}(?:\.[A-Za-z0-9_-]+)?|[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{4,})|hf_[A-Za-z0-9_-]{12,}|github_pat_[A-Za-z0-9_]{12,}|gh[pousr]_[A-Za-z0-9_-]{12,}|xox[baprs]-[A-Za-z0-9-]{10,}|AIza[0-9A-Za-z_-]{16,}|AKIA[0-9A-Z]{16})\b")]
    private static partial Regex TokenPrefixRegex();

    [GeneratedRegex(@"\[([0-9A-Fa-f:.]{2,45})(?:%[A-Za-z0-9_.-]+)?\]")]
    private static partial Regex BracketedIpv6Regex();

    [GeneratedRegex(@"(?<![A-Za-z0-9:.])((?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f:.]{0,15})(?:%[A-Za-z0-9_.-]+)?(?![A-Za-z0-9:.%])")]
    private static partial Regex BareIpv6Regex();

    [GeneratedRegex(@"(?<!\d)(?<!\d\.)(\d{1,3}(?:\.\d{1,3}){3})(?!\d|\.\d)")]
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
        text = NonnumericPortUserinfoRegex().Replace(text, "$1[REDACTED]@");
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
            string ip = match.Groups[1].Value;
            if (!IPAddress.TryParse(ip, out IPAddress? parsedV4) || parsedV4.AddressFamily != AddressFamily.InterNetwork)
            {
                return match.Value;
            }
            if (ip == "0.0.0.0" || IsLocalIpAddress(parsedV4))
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
            return b[0] == 0
                || b[0] == 10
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

    public static string? ParseImportedPowerSchemeGuid(string? powerCfgOutput)
    {
        if (string.IsNullOrWhiteSpace(powerCfgOutput))
        {
            return null;
        }

        string? fromList = ParsePowerPlans(powerCfgOutput)
            .Select(p => p.Guid)
            .FirstOrDefault(g => Guid.TryParse(g, out _));
        if (fromList is not null)
        {
            return fromList;
        }

        foreach (Match match in AnyGuidRegex().Matches(powerCfgOutput))
        {
            string candidate = match.Groups[1].Value;
            if (Guid.TryParse(candidate, out _))
            {
                return candidate;
            }
        }

        return null;
    }

    public static LocalLlmProcessInfo ParseLlmCommandLine(int pid, string name, string? commandLine, double memMb)
    {
        string cmd = commandLine ?? string.Empty;
        int port = 11434;
        var pm = PortRegex().Match(cmd);
        if (pm.Success && int.TryParse(pm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPort) &&
            parsedPort is >= 1 and <= 65535)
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

            string normalizedInstall = Path.GetFullPath(installLoc)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string target = installLoc;
            if (!string.IsNullOrWhiteSpace(launchExe))
            {
                string trimmedExe = launchExe.Trim();
                if (trimmedExe.IndexOfAny(['\r', '\n', '\0']) >= 0 ||
                    !trimmedExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                string candidate = Path.GetFullPath(Path.Combine(installLoc, trimmedExe));
                if (!candidate.StartsWith(normalizedInstall, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                target = candidate;
            }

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

    private const uint IoReparseTagCloudMask = 0xFFFF0FFFu;
    private const uint IoReparseTagCloudBase = 0x9000001Au;
    private const uint IoReparseTagOneDrive = 0x80000021u;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindDataW
    {
        public uint dwFileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint FindFirstFileW(string lpFileName, out Win32FindDataW lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(nint hFindFile);

    internal static bool IsSafeCloudReparseTag(uint reparseTag)
        => (reparseTag & IoReparseTagCloudMask) == IoReparseTagCloudBase ||
           reparseTag == IoReparseTagOneDrive;

    private static bool IsBlockedReparseEntry(FileSystemInfo fsi)
    {
        if (fsi.LinkTarget is not null)
        {
            return true;
        }

        if ((int)fsi.Attributes == -1 || (fsi.Attributes & FileAttributes.ReparsePoint) == 0)
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        return !TryGetWindowsReparseTag(fsi.FullName, out uint tag) || !IsSafeCloudReparseTag(tag);
    }

    private static bool TryGetWindowsReparseTag(string fullPath, out uint reparseTag)
    {
        reparseTag = 0;
        string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return false;
        }

        nint handle = FindFirstFileW(trimmed, out Win32FindDataW data);
        if (handle == new nint(-1))
        {
            return false;
        }

        try
        {
            if ((data.dwFileAttributes & (uint)FileAttributes.ReparsePoint) == 0)
            {
                return false;
            }

            reparseTag = data.dwReserved0;
            return reparseTag != 0;
        }
        finally
        {
            FindClose(handle);
        }
    }

    /// <summary>
    /// Returns true if the target file or any existing ancestor directory is a symbolic link or NTFS junction.
    /// Allows Windows OneDrive cloud-placeholder directories while failing closed on links, junctions, or errors.
    /// </summary>
    public static bool HasSymlinkOrJunctionInPath(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || fullPath.Any(char.IsControl))
            return true;

        try
        {
            string normalized = Path.GetFullPath(fullPath);
            var leafFileInfo = new FileInfo(normalized);
            if (IsBlockedReparseEntry(leafFileInfo))
            {
                return true;
            }

            DirectoryInfo? dir = Directory.Exists(normalized)
                ? new DirectoryInfo(normalized)
                : new DirectoryInfo(Path.GetDirectoryName(normalized) ?? string.Empty);

            while (dir is not null && dir.Parent is not null)
            {
                if (dir.Exists && IsBlockedReparseEntry(dir))
                    return true;
                dir = dir.Parent;
            }
        }
        catch
        {
            return true;
        }

        return false;
    }

    public static string WriteAtomicUtf8Text(string targetPath, string content, Encoding? encoding = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || targetPath.Any(char.IsControl) || HasSymlinkOrJunctionInPath(targetPath))
        {
            throw new UnauthorizedAccessException(
                SanitizeLogText($"Refused symlink/junction output path: '{targetPath}'"));
        }

        string fullPath = Path.GetFullPath(targetPath);
        string? parentDir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        if (HasSymlinkOrJunctionInPath(fullPath))
        {
            throw new UnauthorizedAccessException(
                SanitizeLogText($"Refused symlink/junction output path: '{fullPath}'"));
        }

        Encoding enc = encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        string tmpPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, content, enc);
            if (HasSymlinkOrJunctionInPath(fullPath))
            {
                throw new UnauthorizedAccessException(
                    SanitizeLogText($"Refused symlink/junction output path: '{fullPath}'"));
            }
            File.Move(tmpPath, fullPath, overwrite: true);
            tmpPath = string.Empty;
            return fullPath;
        }
        finally
        {
            if (!string.IsNullOrEmpty(tmpPath))
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }
    }

    public static string ReadSafeTextFile(string targetPath, int maxBytes = 2 * 1024 * 1024, Encoding? encoding = null)
    {
        if (maxBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes), "maxBytes must be positive.");
        }
        if (string.IsNullOrWhiteSpace(targetPath) || targetPath.Any(char.IsControl) || HasSymlinkOrJunctionInPath(targetPath))
        {
            throw new UnauthorizedAccessException(
                SanitizeLogText($"Refused symlink/junction input path: '{targetPath}'"));
        }

        string fullPath = Path.GetFullPath(targetPath);
        var info = new FileInfo(fullPath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Input file not found.", fullPath);
        }
        if (info.Length > maxBytes)
        {
            throw new InvalidDataException($"File exceeds maximum allowed size ({maxBytes} bytes).");
        }
        if (HasSymlinkOrJunctionInPath(fullPath))
        {
            throw new UnauthorizedAccessException(
                SanitizeLogText($"Refused symlink/junction input path: '{fullPath}'"));
        }

        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (HasSymlinkOrJunctionInPath(fullPath))
        {
            throw new UnauthorizedAccessException(
                SanitizeLogText($"Refused symlink/junction input path: '{fullPath}'"));
        }
        if (fs.CanSeek && fs.Length > maxBytes)
        {
            throw new InvalidDataException($"File exceeds maximum allowed size ({maxBytes} bytes).");
        }
        byte[] buffer = new byte[Math.Min(maxBytes + 1, 81920)];
        using var ms = new MemoryStream();
        int read;
        while ((read = fs.Read(buffer, 0, Math.Min(buffer.Length, (maxBytes + 1) - (int)ms.Length))) > 0)
        {
            ms.Write(buffer, 0, read);
            if (ms.Length > maxBytes)
            {
                throw new InvalidDataException($"File exceeds maximum allowed size ({maxBytes} bytes).");
            }
        }

        Encoding enc = encoding ?? Encoding.UTF8;
        return enc.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    public static IEnumerable<string> EnumerateFilesNoReparseFollow(
        string rootDir,
        string searchPattern = "*",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
        {
            yield break;
        }

        try
        {
            var rootInfo = new DirectoryInfo(rootDir);
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0 || rootInfo.LinkTarget is not null)
            {
                yield break;
            }
        }
        catch
        {
            yield break;
        }

        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = stack.Pop();

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(current);
            }
            catch
            {
                subDirs = Array.Empty<string>();
            }

            foreach (string subDir in subDirs)
            {
                try
                {
                    var di = new DirectoryInfo(subDir);
                    if ((di.Attributes & FileAttributes.ReparsePoint) == 0 && di.LinkTarget is null)
                    {
                        stack.Push(subDir);
                    }
                }
                catch
                {
                }
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current, searchPattern);
            }
            catch
            {
                files = Array.Empty<string>();
            }

            foreach (string file in files)
            {
                bool skip = false;
                try
                {
                    var fi = new FileInfo(file);
                    skip = (fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.LinkTarget is not null;
                }
                catch
                {
                    skip = true;
                }

                if (!skip)
                {
                    yield return file;
                }
            }
        }
    }
}
