using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Scans and manages Windows startup autorun entries.
/// </summary>
public interface IStartupService
{
    IReadOnlyList<StartupEntryItem> GetStartupEntries();
    bool RemoveStartupEntry(StartupEntryItem entry);
    bool AddStartupEntry(string name, string executablePath);
}
