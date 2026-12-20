using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Checks GitHub Releases for newer PCMan versions using semantic version comparison.
/// </summary>
public sealed class UpdateService : IUpdateService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/abdelrahmanabuzed-onepice/PCMan/releases/latest";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PCMan-CryoPro-Updater/2.0");
        return client;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        string current = GetCurrentVersionString();
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(LatestReleaseApi, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, false, current, current, string.Empty, $"GitHub check returned HTTP {(int)resp.StatusCode}.");
            }

            string json = await resp.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string latest = root.TryGetProperty("tag_name", out var tag) ? (tag.GetString() ?? current) : current;
            string url = root.TryGetProperty("html_url", out var html) ? (html.GetString() ?? string.Empty) : string.Empty;
            bool isNewer = IsNewerVersion(current, latest);

            string msg = isNewer
                ? $"Update available: {latest} (Current: v{current})."
                : $"You are up to date (v{current} >= {latest}).";

            return new UpdateCheckResult(true, isNewer, current, latest, url, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, current, current, string.Empty, $"Update check offline/unavailable: {ex.Message}");
        }
    }

    public static string GetCurrentVersionString()
    {
        Version? v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? "2.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    public static bool IsNewerVersion(string currentVersion, string candidateVersion)
    {
        if (!TryParseSemVer(currentVersion, out Version? cur) || !TryParseSemVer(candidateVersion, out Version? cand))
        {
            return false;
        }

        return cand > cur;
    }

    public static bool TryParseSemVer(string raw, out Version? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string cleaned = raw.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        if (!Version.TryParse(cleaned, out Version? v))
        {
            return false;
        }

        parsed = new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));
        return true;
    }

    public static OptimizationDiffSummary BuildOptimizationDiff(HardwareSnapshot before, HardwareSnapshot after)
    {
        double ramDelta = Math.Round(before.RamUsedGb - after.RamUsedGb, 2);
        double tempDelta = Math.Round(before.CpuTempCelsius - after.CpuTempCelsius, 1);

        string ramText = ramDelta > 0
            ? string.Create(CultureInfo.InvariantCulture, $"RAM: {before.RamUsedGb:0.0} -> {after.RamUsedGb:0.0} GB (-{ramDelta:0.00} GB)")
            : ramDelta == 0
                ? string.Create(CultureInfo.InvariantCulture, $"RAM: {before.RamUsedGb:0.0} -> {after.RamUsedGb:0.0} GB (0.00 GB)")
                : string.Create(CultureInfo.InvariantCulture, $"RAM: {before.RamUsedGb:0.0} -> {after.RamUsedGb:0.0} GB");

        string tempSign = tempDelta > 0 ? "-" : tempDelta < 0 ? "+" : string.Empty;
        string tempText = before.CpuTempCelsius > 0 && after.CpuTempCelsius > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Temp: {before.CpuTempCelsius:0.0} -> {after.CpuTempCelsius:0.0}°C ({tempSign}{Math.Abs(tempDelta):0.0}°C)")
            : "Temp: N/A";

        return new OptimizationDiffSummary(
            before.RamUsedGb, after.RamUsedGb,
            before.CpuTempCelsius, after.CpuTempCelsius,
            $"{ramText}  |  {tempText}");
    }
}
