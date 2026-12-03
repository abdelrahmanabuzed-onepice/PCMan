using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Inspects running llama-server/ollama instances, scans GGUF models, and tests local inference latency.
/// </summary>
public sealed partial class AiStudioService : IAiStudioService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    [GeneratedRegex(@"--port\s+(\d+)")]
    private static partial Regex PortRegex();

    [GeneratedRegex(@"--threads\s+(\d+)")]
    private static partial Regex ThreadsRegex();

    [GeneratedRegex(@"--fit-ctx\s+(\d+)|--ctx-size\s+(\d+)|-c\s+(\d+)")]
    private static partial Regex CtxRegex();

    [GeneratedRegex(@"--api-key\s+(\S+)")]
    private static partial Regex ApiKeyRegex();

    public Task<IReadOnlyList<LocalLlmProcessInfo>> DetectRunningServersAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<LocalLlmProcessInfo>>(() =>
        {
            var list = new List<LocalLlmProcessInfo>();
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, Name, CommandLine, WorkingSetSize FROM Win32_Process WHERE Name = 'llama-server.exe' OR Name = 'ollama.exe'");

                foreach (ManagementBaseObject obj in searcher.Get())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int pid = Convert.ToInt32(obj["ProcessId"] ?? 0);
                    string name = obj["Name"]?.ToString() ?? "llm";
                    string cmd = obj["CommandLine"]?.ToString() ?? string.Empty;
                    double memMb = Math.Round(Convert.ToDouble(obj["WorkingSetSize"] ?? 0) / (1024.0 * 1024.0), 1);

                    int port = 11434;
                    var pm = PortRegex().Match(cmd);
                    if (pm.Success && int.TryParse(pm.Groups[1].Value, out int parsedPort))
                    {
                        port = parsedPort;
                    }

                    string threads = ThreadsRegex().Match(cmd).Success ? ThreadsRegex().Match(cmd).Groups[1].Value : "auto";
                    var cm = CtxRegex().Match(cmd);
                    string ctx = cm.Success ? (cm.Groups[1].Value + cm.Groups[2].Value + cm.Groups[3].Value) : "default";
                    bool hasMlock = cmd.Contains("mlock", StringComparison.OrdinalIgnoreCase);

                    string flags = $"Port {port} • Threads: {threads} • Ctx: {ctx}" + (hasMlock ? " • mlock ON" : string.Empty);
                    list.Add(new LocalLlmProcessInfo(pid, name, port, memMb, flags, hasMlock));
                }
            }
            catch
            {
                // WMI query failed.
            }

            return list;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<LocalGgufModelInfo>> ScanLocalModelsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<LocalGgufModelInfo>>(() =>
        {
            var models = new List<LocalGgufModelInfo>();
            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var dirs = new[]
            {
                Path.Combine(userHome, ".lmstudio", "models"),
                Path.Combine(userHome, ".ollama", "models")
            };

            foreach (string dir in dirs.Where(Directory.Exists))
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*.gguf", new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(file);
                        models.Add(new LocalGgufModelInfo(info.Name, info.FullName, Math.Round(info.Length / (1024.0 * 1024.0 * 1024.0), 2)));
                    }
                    catch
                    {
                        // Skip inaccessible model file.
                    }
                }
            }

            return models.OrderByDescending(m => m.SizeGb).ToList();
        }, cancellationToken);
    }

    public async Task<LlmPingResult> TestLocalLlmAsync(LocalLlmProcessInfo server, string prompt = "Say hi in 3 words.", CancellationToken cancellationToken = default)
    {
        string? apiKey = ReadApiKeyForPid(server.Pid);
        var payload = JsonSerializer.Serialize(new
        {
            model = "local",
            messages = new[] { new { role = "user", content = prompt } },
            max_tokens = 64
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}/v1/chat/completions")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage resp = await Http.SendAsync(req, cancellationToken);
            sw.Stop();
            string json = await resp.Content.ReadAsStringAsync(cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new LlmPingResult(false, Math.Round(sw.Elapsed.TotalSeconds, 2), 0, $"HTTP {(int)resp.StatusCode}");
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
            int tokens = root.TryGetProperty("usage", out var u) && u.TryGetProperty("completion_tokens", out var ct) ? ct.GetInt32() : 0;

            string preview = string.IsNullOrWhiteSpace(content) ? "(Reasoning tokens only — increase max_tokens)" : content.Trim();
            return new LlmPingResult(true, Math.Round(sw.Elapsed.TotalSeconds, 2), tokens, preview);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new LlmPingResult(false, Math.Round(sw.Elapsed.TotalSeconds, 2), 0, ex.Message);
        }
    }

    private static string? ReadApiKeyForPid(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                string cmd = obj["CommandLine"]?.ToString() ?? string.Empty;
                var m = ApiKeyRegex().Match(cmd);
                if (m.Success)
                {
                    return m.Groups[1].Value;
                }
            }
        }
        catch
        {
            // Ignore.
        }

        return null;
    }
}
