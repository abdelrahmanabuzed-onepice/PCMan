using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Inspects drive health, cleans Recycle Bin / Shader / Update caches, and finds large files.
/// </summary>
public interface IStorageService
{
    IReadOnlyList<DriveHealthItem> GetDrives();
    bool EmptyRecycleBin();
    Task<IReadOnlyList<LargeFileItem>> FindLargeFilesAsync(int minSizeMb = 100, int maxResults = 15, CancellationToken cancellationToken = default);
    Task<(double FreedMb, int FilesDeleted)> CleanUpdateAndShaderCachesAsync(CancellationToken cancellationToken = default);
}
