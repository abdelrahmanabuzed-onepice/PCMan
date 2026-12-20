using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Manages installed games discovery, search filtering, and launch boost.
/// </summary>
public partial class GamesViewModel : ObservableObject
{
    private readonly IGameLibraryService _gameService;
    private readonly IPerformanceService _performanceService;
    private List<GameEntry> _allGames = new();

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private bool _boostPowerPlanOnLaunch = true;
    [ObservableProperty] private bool _windowsGameModeEnabled = ReadWindowsGameModeState();
    [ObservableProperty] private string _statusMessage = "Click Scan Library to discover installed games.";

    public ObservableCollection<GameEntry> FilteredGames { get; } = new();

    public GamesViewModel(IGameLibraryService gameService, IPerformanceService performanceService)
    {
        _gameService = gameService;
        _performanceService = performanceService;
    }

    private static bool ReadWindowsGameModeState()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar");
            return key?.GetValue("AutoGameModeEnabled") is int v ? v != 0 : true;
        }
        catch
        {
            return true;
        }
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    partial void OnWindowsGameModeEnabledChanged(bool value)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar");
            if (key is null)
            {
                StatusMessage = "Could not open Windows GameBar registry key.";
                return;
            }
            key.SetValue("AutoGameModeEnabled", value ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
            StatusMessage = $"Windows Game Mode {(value ? "Enabled" : "Disabled")}.";
        }
        catch (Exception ex)
        {
            StatusMessage = PCMan.Helpers.DiagnosticLogHelper.SanitizeLogText($"Could not update Windows Game Mode: {ex.Message}");
        }
    }

    [RelayCommand]
    private void AddCustomGame()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Game Executable",
            Filter = "Executable Files (*.exe)|*.exe"
        };

        if (dlg.ShowDialog() == true)
        {
            string title = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            string dir = System.IO.Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
            _allGames.Insert(0, new GameEntry(title, "Custom", dir, dlg.FileName));
            ApplyFilter();
            StatusMessage = $"Added custom game: {title}";
        }
    }

    [RelayCommand]
    private async Task ScanGamesAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        StatusMessage = "Scanning Steam & Epic Games libraries...";
        try
        {
            var found = await _gameService.ScanInstalledGamesAsync();
            _allGames = found.ToList();
            ApplyFilter();
            StatusMessage = $"Found {_allGames.Count} installed game(s).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task LaunchGameAsync(GameEntry? game)
    {
        if (game is null)
        {
            return;
        }

        if (BoostPowerPlanOnLaunch)
        {
            var plans = await _performanceService.GetPowerPlansAsync();
            PowerPlanInfo? highPerf = plans.FirstOrDefault(p =>
                p.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Contains("High performance", StringComparison.OrdinalIgnoreCase));

            if (highPerf is not null && !highPerf.IsActive)
            {
                await _performanceService.SetActivePowerPlanAsync(highPerf.Guid);
            }
        }

        bool launched = _gameService.LaunchGame(game);
        StatusMessage = launched
            ? $"Launched {game.Title}."
            : $"Failed to launch {game.Title}.";
    }

    private void ApplyFilter()
    {
        FilteredGames.Clear();
        IEnumerable<GameEntry> matches = string.IsNullOrWhiteSpace(SearchQuery)
            ? _allGames
            : _allGames.Where(g =>
                g.Title.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                g.Platform.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase));

        foreach (GameEntry game in matches)
        {
            FilteredGames.Add(game);
        }
    }
}
