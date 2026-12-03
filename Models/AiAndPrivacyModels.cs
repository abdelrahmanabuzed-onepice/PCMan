namespace PCMan.Models;

/// <summary>
/// Detected running local LLM server process.
/// </summary>
public sealed record LocalLlmProcessInfo(
    int Pid,
    string Name,
    int Port,
    double MemoryMb,
    string FlagsSummary,
    bool HasMlockWarning);

/// <summary>
/// Local GGUF model file discovered on disk.
/// </summary>
public sealed record LocalGgufModelInfo(
    string FileName,
    string FullPath,
    double SizeGb);

/// <summary>
/// Result of a live local LLM quick-ping test.
/// </summary>
public sealed record LlmPingResult(
    bool Success,
    double ElapsedSeconds,
    int CompletionTokens,
    string ReplyPreview);

/// <summary>
/// Privacy trace cleanup summary.
/// </summary>
public sealed record PrivacyCleanReport(
    int RecentFilesCleared,
    int ThumbnailFilesCleared,
    int WerDumpsCleared,
    bool ClipboardCleared,
    double FreedMb);
