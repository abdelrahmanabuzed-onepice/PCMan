using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Inspects running llama-server/ollama instances, scans GGUF models, and tests local inference latency.
/// </summary>
public sealed class AiStudioService : IAiStudioService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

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

                    list.Add(DiagnosticLogHelper.ParseLlmCommandLine(pid, name, cmd, memMb));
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
        if (server.Port is < 1 or > 65535)
        {
            return new LlmPingResult(false, 0, 0, $"Invalid local server port: {server.Port}.");
        }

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
                string detail = TryExtractLlmError(json);
                string suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $": {detail}";
                return new LlmPingResult(false, Math.Round(sw.Elapsed.TotalSeconds, 2), 0, $"HTTP {(int)resp.StatusCode}{suffix}");
            }

            if (!TryParseChatCompletionResponse(json, out string preview, out int tokens, out string errorMsg))
            {
                return new LlmPingResult(false, Math.Round(sw.Elapsed.TotalSeconds, 2), 0, errorMsg);
            }

            return new LlmPingResult(true, Math.Round(sw.Elapsed.TotalSeconds, 2), tokens, preview);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new LlmPingResult(false, Math.Round(sw.Elapsed.TotalSeconds, 2), 0, DiagnosticLogHelper.SanitizeLogText(ex.Message));
        }
    }

    public static bool TryParseChatCompletionResponse(string json, out string preview, out int tokens, out string errorMessage)
    {
        preview = string.Empty;
        tokens = 0;
        errorMessage = string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                errorMessage = "Malformed LLM JSON response.";
                return false;
            }

            if (root.TryGetProperty("usage", out var u) &&
                u.ValueKind == JsonValueKind.Object &&
                u.TryGetProperty("completion_tokens", out var ct) &&
                ct.ValueKind == JsonValueKind.Number &&
                ct.TryGetInt32(out int parsedTokens))
            {
                tokens = Math.Max(0, parsedTokens);
            }

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.ValueKind == JsonValueKind.Object &&
                    first.TryGetProperty("message", out var msgObj) &&
                    msgObj.ValueKind == JsonValueKind.Object &&
                    msgObj.TryGetProperty("content", out var contentProp) &&
                    contentProp.ValueKind == JsonValueKind.String)
                {
                    string content = contentProp.GetString() ?? string.Empty;
                    preview = string.IsNullOrWhiteSpace(content)
                        ? "(Reasoning tokens only — increase max_tokens)"
                        : DiagnosticLogHelper.SanitizeLogText(content.Trim());
                    return true;
                }
            }

            string errDetail = TryExtractLlmError(root);
            errorMessage = string.IsNullOrWhiteSpace(errDetail)
                ? "LLM response did not contain a valid chat completion choice."
                : errDetail;
            return false;
        }
        catch (JsonException)
        {
            errorMessage = "Malformed JSON returned by local LLM server.";
            return false;
        }
    }

    private static string TryExtractLlmError(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return TryExtractLlmError(doc.RootElement);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string TryExtractLlmError(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("error", out var err))
        {
            if (err.ValueKind == JsonValueKind.Object &&
                err.TryGetProperty("message", out var msg) &&
                msg.ValueKind == JsonValueKind.String)
            {
                return DiagnosticLogHelper.SanitizeLogText(msg.GetString() ?? string.Empty);
            }

            if (err.ValueKind == JsonValueKind.String)
            {
                return DiagnosticLogHelper.SanitizeLogText(err.GetString() ?? string.Empty);
            }
        }

        return string.Empty;
    }

    private static string? ReadApiKeyForPid(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                string cmd = obj["CommandLine"]?.ToString() ?? string.Empty;
                string? apiKey = DiagnosticLogHelper.ExtractApiKeyFromCommandLine(cmd);
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    return apiKey;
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
