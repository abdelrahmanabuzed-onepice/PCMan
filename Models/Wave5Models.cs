namespace PCMan.Models;

/// <summary>
/// User PATH environment variable entry with existence validation.
/// </summary>
public sealed record PathEntryItem(
    string DirectoryPath,
    bool Exists,
    string Status);

/// <summary>
/// Third-party Windows Scheduled Task entry.
/// </summary>
public sealed record ScheduledTaskItem(
    string TaskName,
    string Status,
    string NextRunTime);

/// <summary>
/// Action entry displayed inside the Ctrl+K Quick Command Palette.
/// </summary>
public sealed record PaletteCommandItem(
    string Title,
    string Category,
    string Key);
