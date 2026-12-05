using System.IO;
using PCMan.Helpers;
using PCMan.Models;
using PCMan.Services;
using PCMan.ViewModels;
using Xunit;

namespace PCMan.Tests;

public sealed class WaveFeaturesTests
{
    [Fact]
    public void SparklineHelper_ComputeCoordinates_HandlesEmptySingleAndMultipleSamples()
    {
        Assert.Empty(SparklineHelper.ComputeCoordinates(Array.Empty<double>(), 200, 40));

        var single = SparklineHelper.ComputeCoordinates(new[] { 50.0 }, 200, 40);
        Assert.Equal(2, single.Count);
        Assert.Equal((0, 20), single[0]);
        Assert.Equal((200, 20), single[1]);

        var multi = SparklineHelper.ComputeCoordinates(new[] { 0.0, 50.0, 100.0 }, 200, 40);
        Assert.Equal(3, multi.Count);
        Assert.Equal((0, 40), multi[0]);
        Assert.Equal((100, 20), multi[1]);
        Assert.Equal((200, 0), multi[2]);
    }

    [Theory]
    [InlineData(35, 10, 0.65, 1.0)]
    [InlineData(85, 95, 2.5, 2.85)]
    [InlineData(double.NaN, 0, 0.65, 0.7)]
    public void SparklineHelper_ComputeFanSpeedRatio_StaysWithinExpectedBounds(double temp, double load, double minExpected, double maxExpected)
    {
        double ratio = SparklineHelper.ComputeFanSpeedRatio(temp, load);
        Assert.InRange(ratio, minExpected, maxExpected);
    }

    [Theory]
    [InlineData(0, "#00E5FF")]
    [InlineData(52, "#00E5FF")]
    [InlineData(70, "#F59E0B")]
    [InlineData(84, "#EF4444")]
    public void SparklineHelper_GetThermalHexColor_ReturnsExpectedColor(double temp, string expectedHex)
    {
        Assert.Equal(expectedHex, SparklineHelper.GetThermalHexColor(temp));
    }

    [Fact]
    public void SparklineHelper_FormatSessionStats_FormatsCleanly()
    {
        Assert.Contains("Collecting samples", SparklineHelper.FormatSessionStats(0, 0, 0, 0, 0, 0));
        string text = SparklineHelper.FormatSessionStats(42.5, 58.0, 74.2, 3850, 14.2, 20);
        Assert.Contains("42.5/58.0/74.2", text);
        Assert.Contains("3850 MHz", text);
        Assert.Contains("14.2 GB", text);
        Assert.Contains("(20 samples)", text);
    }

    [Fact]
    public void SettingsService_SavesLoadsAndClampsOutOfRangeValues()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"pcman_test_settings_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new SettingsService(tempPath);
            var defaults = svc.Load();
            Assert.True(defaults.AutoCoolGuardEnabled);
            Assert.Equal("Cryo Cyan", defaults.ThemePreset);

            svc.Save(new AppSettings(
                AutoCoolGuardEnabled: false,
                AutoCoolThresholdCelsius: 150, // should clamp to 95
                AutoRamWatchdogEnabled: true,
                RamWatchdogMinFreeGb: 0.1, // should clamp to 0.5
                PollingIntervalMs: 100, // should clamp to 1000
                AutoGameBoostEnabled: false,
                AutoMaintenanceMinutes: 999, // should clamp to 240
                ThemePreset: "Obsidian Gold"));

            var loaded = svc.Load();
            Assert.False(loaded.AutoCoolGuardEnabled);
            Assert.Equal(95, loaded.AutoCoolThresholdCelsius);
            Assert.Equal(0.5, loaded.RamWatchdogMinFreeGb);
            Assert.Equal(1000, loaded.PollingIntervalMs);
            Assert.Equal(240, loaded.AutoMaintenanceMinutes);
            Assert.Equal("Obsidian Gold", loaded.ThemePreset);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void ActivityLogService_RecordsRetrievesAndClears()
    {
        string tempLog = Path.Combine(Path.GetTempPath(), $"pcman_test_activity_{Guid.NewGuid():N}.log");
        try
        {
            var log = new ActivityLogService(tempLog);
            log.Record("Optimize", "Freed 800 MB");
            log.Record("Cooling", "Set Silent Cool");

            var recent = log.GetRecent(10);
            Assert.Equal(2, recent.Count);
            Assert.Equal("Cooling", recent[0].Category);
            Assert.True(File.Exists(tempLog));

            log.Clear();
            Assert.Empty(log.GetRecent(10));
        }
        finally
        {
            if (File.Exists(tempLog)) File.Delete(tempLog);
        }
    }

    [Theory]
    [InlineData("Cryo Cyan", true)]
    [InlineData("Obsidian Gold", true)]
    [InlineData("Crimson ROG", true)]
    [InlineData("Emerald Matrix", true)]
    [InlineData("UnknownTheme", false)]
    public void ThemeHelper_ApplyTheme_ValidatesPresetName(string preset, bool expected)
    {
        Assert.Equal(expected, ThemeHelper.ApplyTheme(preset));
    }

    [Theory]
    [InlineData("2.0.0", "v2.29.0", true)]
    [InlineData("v2.29.0", "2.29.0", false)]
    [InlineData("2.29", "v2.29.0", false)]
    [InlineData("2.29", "v2.30", true)]
    [InlineData("2.29.0", "v1.25.0", false)]
    [InlineData("1.25.0", "v2.0.0-beta", true)]
    [InlineData("invalid", "2.0.0", false)]
    public void UpdateService_IsNewerVersion_ComparesSemanticVersions(string current, string candidate, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsNewerVersion(current, candidate));
    }

    [Fact]
    public void UpdateService_BuildOptimizationDiff_ComputesRamAndTempDelta()
    {
        var before = new HardwareSnapshot("CPU", 50, 74.5, 3600, 30, 2000, "GPU", 20, 60, 500, 4096, 100, 8, 1200, 12.4, 16.0, 77.5, 50);
        var after = new HardwareSnapshot("CPU", 20, 66.0, 2400, 18, 1800, "GPU", 10, 55, 450, 4096, 80, 8, 1000, 10.9, 16.0, 68.1, 46);

        var diff = UpdateService.BuildOptimizationDiff(before, after);
        Assert.Equal(12.4, diff.RamBeforeGb);
        Assert.Equal(10.9, diff.RamAfterGb);
        Assert.Contains("-1.50 GB", diff.FormattedSummary);
        Assert.Contains("-8.5°C", diff.FormattedSummary);
    }

    [Fact]
    public void ActivityLogService_PersistsAcrossInstances()
    {
        string tempLog = Path.Combine(Path.GetTempPath(), $"pcman_test_activity_persist_{Guid.NewGuid():N}.log");
        try
        {
            var first = new ActivityLogService(tempLog);
            first.Record("System", "Booted");
            first.Record("Optimize", "Trimmed RAM");

            var reloaded = new ActivityLogService(tempLog);
            var recent = reloaded.GetRecent(10);
            Assert.Equal(2, recent.Count);
            Assert.Equal("Optimize", recent[0].Category);
            Assert.Equal("Trimmed RAM", recent[0].Message);
            Assert.Equal("System", recent[1].Category);
        }
        finally
        {
            if (File.Exists(tempLog)) File.Delete(tempLog);
        }
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\My App\\uninstall.exe\" /S", true, "C:\\Program Files\\My App\\uninstall.exe", "/S")]
    [InlineData("C:\\Program Files\\App\\unins000.exe /SILENT", true, "C:\\Program Files\\App\\unins000.exe", "/SILENT")]
    [InlineData("MsiExec.exe /I{1234-5678}", true, "MsiExec.exe", "/I{1234-5678}")]
    [InlineData("cmd.exe /c calc.exe", false, "", "")]
    [InlineData("powershell.exe -Command calc", false, "", "")]
    [InlineData("", false, "", "")]
    public void SystemInspectorService_TryParseUninstallCommand_ParsesAndRejectsUnsafeShells(
        string raw, bool expectedOk, string expectedExe, string expectedArgs)
    {
        bool ok = SystemInspectorService.TryParseUninstallCommand(raw, out string exe, out string args);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedExe, exe);
        Assert.Equal(expectedArgs, args);
    }

    [Fact]
    public void PowerUserService_ParseCsvRow_HandlesCommasAndEscapedQuotes()
    {
        string[] cols = PowerUserService.ParseCsvRow("\"\\Vendor\\App \"\"Updater\"\", v2\",\"01/01/2026\",\"Ready\"");
        Assert.Equal(3, cols.Length);
        Assert.Equal("\\Vendor\\App \"Updater\", v2", cols[0]);
        Assert.Equal("01/01/2026", cols[1]);
        Assert.Equal("Ready", cols[2]);
    }

    [Fact]
    public void DiagnosticsViewModel_BuildMarkdownAuditBundle_SanitizesPathsSecretsAndIps()
    {
        var specs = new SystemSpecs("Win11", "24H2", "x64", "OEM", "Board", "1.0", "CPU", "8/16", "16 GB", "GPU",
            Array.Empty<StorageDriveSpec>(), Array.Empty<NetworkAdapterSpec>());
        var snap = new HardwareSnapshot("CPU", 10, 50, 3000, 15, 0, "GPU", 5, 40, 0, 0, 0, 0, 0, 4, 16, 25, 0);
        var errors = new[]
        {
            new SystemEventItem(new DateTime(2026, 12, 5, 10, 0, 0), "Disk",
                @"Failed C:\Users\Alice\secret.bin to 198.51.100.9 password=MySecret99")
        };

        string md = DiagnosticsViewModel.BuildMarkdownAuditBundle(specs, snap, errors, new DateTime(2026, 12, 5, 10, 5, 0));

        Assert.DoesNotContain("Alice", md);
        Assert.DoesNotContain("198.51.100.9", md);
        Assert.DoesNotContain("MySecret99", md);
        Assert.Contains(@"C:\Users\<USER>\secret.bin", md);
        Assert.Contains("[REDACTED-IP]", md);
        Assert.Contains("password=[REDACTED]", md);
    }
}
