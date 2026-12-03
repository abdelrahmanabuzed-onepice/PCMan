using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Discovers local LLM servers/models and benchmarks live prompt latency.
/// </summary>
public interface IAiStudioService
{
    Task<IReadOnlyList<LocalLlmProcessInfo>> DetectRunningServersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LocalGgufModelInfo>> ScanLocalModelsAsync(CancellationToken cancellationToken = default);
    Task<LlmPingResult> TestLocalLlmAsync(LocalLlmProcessInfo server, string prompt = "Say hi in 3 words.", CancellationToken cancellationToken = default);
}
