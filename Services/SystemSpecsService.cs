using System.Management;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Queries Windows Management Instrumentation (WMI) for static system and IT hardware specifications.
/// </summary>
public sealed class SystemSpecsService : ISystemSpecsService
{
    public Task<SystemSpecs> GetSystemSpecsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var os = QueryFirst("SELECT Caption, Version, OSArchitecture FROM Win32_OperatingSystem");
            var board = QueryFirst("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            var bios = QueryFirst("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
            var cpu = QueryFirst("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");

            string ramSummary = BuildRamSummary();
            string gpuSummary = BuildGpuSummary();
            var drives = BuildStorageDrives();
            var adapters = BuildNetworkAdapters();

            string cores = cpu.TryGetValue("NumberOfCores", out string? c) ? c : "?";
            string threads = cpu.TryGetValue("NumberOfLogicalProcessors", out string? t) ? t : "?";

            return new SystemSpecs(
                OsName: GetOrDefault(os, "Caption", "Windows"),
                OsVersion: GetOrDefault(os, "Version", "Unknown"),
                Architecture: GetOrDefault(os, "OSArchitecture", Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit"),
                MotherboardManufacturer: GetOrDefault(board, "Manufacturer", "Unknown"),
                MotherboardProduct: GetOrDefault(board, "Product", "Unknown"),
                BiosVersion: GetOrDefault(bios, "SMBIOSBIOSVersion", "Unknown"),
                CpuName: GetOrDefault(cpu, "Name", "Unknown Processor").Trim(),
                CpuCoresThreads: $"{cores} Cores / {threads} Threads",
                RamSummary: ramSummary,
                GpuSummary: gpuSummary,
                StorageDrives: drives,
                NetworkAdapters: adapters);
        }, cancellationToken);
    }

    private static string BuildRamSummary()
    {
        var modules = QueryAll("SELECT Capacity, Speed FROM Win32_PhysicalMemory");
        if (modules.Count == 0)
        {
            return "Unknown";
        }

        long totalBytes = 0;
        var speeds = new HashSet<string>();

        foreach (var mod in modules)
        {
            if (mod.TryGetValue("Capacity", out string? capStr) && long.TryParse(capStr, out long cap))
            {
                totalBytes += cap;
            }

            if (mod.TryGetValue("Speed", out string? spd) && !string.IsNullOrWhiteSpace(spd))
            {
                speeds.Add($"{spd} MT/s");
            }
        }

        double totalGb = Math.Round(totalBytes / (1024.0 * 1024.0 * 1024.0), 1);
        string speedText = speeds.Count > 0 ? $" @ {string.Join("/", speeds)}" : string.Empty;
        return $"{totalGb} GB ({modules.Count} DIMM{(modules.Count == 1 ? string.Empty : "s")}){speedText}";
    }

    private static string BuildGpuSummary()
    {
        var gpus = QueryAll("SELECT Name FROM Win32_VideoController");
        var names = gpus
            .Select(g => GetOrDefault(g, "Name", string.Empty))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();

        return names.Count > 0 ? string.Join(" + ", names) : "Unknown GPU";
    }

    private static IReadOnlyList<StorageDriveSpec> BuildStorageDrives()
    {
        var drives = QueryAll("SELECT Model, InterfaceType, Size FROM Win32_DiskDrive");
        var list = new List<StorageDriveSpec>();

        foreach (var d in drives)
        {
            string model = GetOrDefault(d, "Model", "Unknown Drive");
            string iface = GetOrDefault(d, "InterfaceType", "Unknown");
            string sizeDisplay = "Unknown";

            if (d.TryGetValue("Size", out string? sizeStr) && long.TryParse(sizeStr, out long bytes) && bytes > 0)
            {
                double gb = bytes / (1024.0 * 1024.0 * 1024.0);
                sizeDisplay = gb >= 1000 ? $"{Math.Round(gb / 1024.0, 2)} TB" : $"{Math.Round(gb, 0)} GB";
            }

            list.Add(new StorageDriveSpec(model, iface, sizeDisplay));
        }

        return list;
    }

    private static IReadOnlyList<NetworkAdapterSpec> BuildNetworkAdapters()
    {
        var adapters = QueryAll("SELECT Name, MACAddress, Speed, PhysicalAdapter FROM Win32_NetworkAdapter WHERE PhysicalAdapter = True");
        var list = new List<NetworkAdapterSpec>();

        foreach (var a in adapters)
        {
            string name = GetOrDefault(a, "Name", "Network Adapter");
            string mac = GetOrDefault(a, "MACAddress", "N/A");
            string speedDisplay = "N/A";

            if (a.TryGetValue("Speed", out string? spdStr) && long.TryParse(spdStr, out long bps) && bps > 0 && bps < 1_000_000_000_000)
            {
                double mbps = bps / 1_000_000.0;
                speedDisplay = mbps >= 1000 ? $"{Math.Round(mbps / 1000.0, 1)} Gbps" : $"{Math.Round(mbps, 0)} Mbps";
            }

            list.Add(new NetworkAdapterSpec(name, mac, speedDisplay));
        }

        return list;
    }

    private static Dictionary<string, string> QueryFirst(string wql)
    {
        var all = QueryAll(wql);
        return all.Count > 0 ? all[0] : new Dictionary<string, string>();
    }

    private static List<Dictionary<string, string>> QueryAll(string wql)
    {
        var results = new List<Dictionary<string, string>>();
        try
        {
            using var searcher = new ManagementObjectSearcher(wql);
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (PropertyData prop in obj.Properties)
                {
                    if (prop.Value is not null)
                    {
                        row[prop.Name] = prop.Value.ToString() ?? string.Empty;
                    }
                }
                results.Add(row);
            }
        }
        catch
        {
            // Return partial/empty results if WMI class is restricted or unavailable.
        }

        return results;
    }

    private static string GetOrDefault(IReadOnlyDictionary<string, string> dict, string key, string fallback)
        => dict.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;
}
