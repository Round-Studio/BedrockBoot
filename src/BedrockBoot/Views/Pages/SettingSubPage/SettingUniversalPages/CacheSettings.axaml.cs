/*
 * BedrockBoot - A launcher for Minecraft Bedrock Edition.
 * Copyright (C) 2025-2026 Round-Studio
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */


using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.Pages.SettingSubPage.SettingGamePages;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Helper;
using Kind = BedrockBoot.Standard.Enum.Config.CacheCleanupCategories;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;

public partial class CacheSettings : ISettingPage
{
    private const string Key = "Settings.Universal.Cache.";
    private CacheManagement.Preview? _preview;
    private bool _busy;
    private bool _initialized;
    private StorageScanCache.Launcher? _summary;
    private readonly HashSet<UserControl> _visiblePages = [];
    private Vector _scrollOffset;
    private GameDirectoryStorageCard? _returnCard;

    public CacheSettings()
    {
        InitializeComponent();
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "Setting.Universal.Breadcrumb.Root",
                ItemClickAction = _ => MainSettingPage.NavigateTo(new SettingUniversal())
            },
            new() { ItemName = Key + "Title" }
        };
        var savedDays = GlobalModel.Config.Data.CacheAutoCleanupDays;
        foreach (var days in CacheManagement.AutoCleanupAges)
            AutoCleanupBox.Items.Add(days == 0 ? Localizer.Get(Key + "AutoCleanupOff") : Localizer.Get(Key + "AutoCleanupDays", days));
        AutoCleanupBox.SelectedIndex = Math.Max(0, Array.IndexOf(CacheManagement.AutoCleanupAges, savedDays));
        AutoCategoriesCard.IsEnabled = AutoCleanupBox.SelectedIndex > 0;
        AutoCleanupBox.SelectionChanged += AutoCleanup_OnSelectionChanged;
        SetAutoCategories(GlobalModel.Config.Data.CacheAutoCleanupCategories);
        foreach (var checkbox in new[] { AutoImages, AutoVersions, AutoTranslations, AutoCurseForgeSearch, AutoPackages })
            checkbox.IsCheckedChanged += AutoCategories_OnIsCheckedChanged;
        ObserveChanges(this);
        Loaded += async (_, _) =>
        {
            if (DirectoryCards.Children.Count == 0) LoadDirectories();
            if (_returnCard is { } card)
            {
                _returnCard = null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsLoaded) return;
                    OverviewScroll.Offset = _scrollOffset;
                    var top = card.TranslatePoint(default, OverviewScroll)?.Y;
                    if (top >= OverviewScroll.Viewport.Height || top + card.Bounds.Height <= 0)
                        card.BringIntoView();
                }, DispatcherPriority.Loaded);
            }
            if (_initialized)
            {
                if (!_busy) LastScanTime.Text = ScanTime(_summary?.ScannedAt);
                return;
            }
            LastScanTime.Text = Localizer.Get(Key + "ScanRestore");
            _initialized = true;
            SetBusy(true);
            try
            {
                var key = StorageScanCache.LauncherKey(CurrentRoots());
                var gate = StorageRefresh.Gate(key);
                await gate.WaitAsync();
                try
                {
                    var summary = await StorageScanCache.LoadLauncherAsync(key);
                    if (summary != null) ShowSummary(summary);
                }
                finally { gate.Release(); }
            }
            finally { SetBusy(false); }
        };
    }

    internal void OpenDirectory(GameDirectoryStorageCard card)
    {
        _scrollOffset = OverviewScroll.Offset;
        _returnCard = card;
        var detail = new DirectoryStorageSettings(this, card);
        ObserveChanges(detail);
        MainSettingPage.NavigateTo(detail);
    }

    // The two settings pages overlap during navigation. Keep exactly one set of listeners
    // for the whole visit, including cleanups that finish while viewing a different folder.
    private void ObserveChanges(UserControl page)
    {
        page.Loaded += (_, _) =>
        {
            if (!_visiblePages.Add(page) || _visiblePages.Count != 1) return;
            StorageRefresh.GameUpdated += OnGameUpdated;
            StorageRefresh.LauncherUpdated += OnLauncherUpdated;
        };
        page.Unloaded += (_, _) =>
        {
            if (!_visiblePages.Remove(page) || _visiblePages.Count != 0) return;
            StorageRefresh.GameUpdated -= OnGameUpdated;
            StorageRefresh.LauncherUpdated -= OnLauncherUpdated;
            foreach (var card in DirectoryCards.Children.OfType<GameDirectoryStorageCard>())
                card.StopScan();
        };
    }

    private void OnGameUpdated(StorageScanCache.Game result, bool saved)
    {
        foreach (var card in DirectoryCards.Children.OfType<GameDirectoryStorageCard>())
            card.ApplyUpdate(result, saved);
    }

    private void OnLauncherUpdated(string key, StorageScanCache.Launcher summary)
    {
        if (_busy || key != StorageScanCache.LauncherKey(CurrentRoots())) return;
        _preview = null;
        ShowSummary(summary);
        SetBusy(false);
    }

    private void ResourceSharing_OnClick(object? sender, RoutedEventArgs e) =>
        MainSettingPage.NavigateTo(new GameFolders());

    private void LoadDirectories()
    {
        DirectoryCards.Children.Clear();
        var seen = new HashSet<string>(CacheFiles.PathComparer);
        foreach (var folder in GlobalModel.Config.Data.GameFolders)
        {
            if (string.IsNullOrWhiteSpace(folder.GameFolderPath)) continue;
            try
            {
                var root = Path.TrimEndingDirectorySeparator(GameInfoHelper.ResolveGamePath(folder.GameFolderPath));
                if (!seen.Add(root)) continue;
                DirectoryCards.Children.Add(new GameDirectoryStorageCard(root, GameFolderHelper.GetDisplayName(folder),
                    this, showDivider: DirectoryCards.Children.Count > 0));
            }
            catch (Exception e) when (CacheFiles.IsFileError(e))
            {
                DirectoryCards.Children.Add(new TextBlock { Text = folder.GameFolderPath + " · " + Localizer.Get(Key + "InstalledFailed") });
            }
        }
        if (DirectoryCards.Children.Count == 0)
            DirectoryCards.Children.Add(new TextBlock { Text = Localizer.Get(Key + "SharingNoRoot") });
    }

    private void AutoCleanup_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var index = AutoCleanupBox.SelectedIndex;
        AutoCategoriesCard.IsEnabled = index > 0;
        if (index < 0) return;

        var config = GlobalModel.Config;
        var previousDays = config.Data.CacheAutoCleanupDays;
        var days = CacheManagement.AutoCleanupAges[index];
        if (days == previousDays) return;

        config.Data.CacheAutoCleanupDays = days;
        try
        {
            config.Save();
            AutoCleanupStatus.IsVisible = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            config.Data.CacheAutoCleanupDays = previousDays;
            AutoCleanupBox.SelectedIndex = Math.Max(0, Array.IndexOf(CacheManagement.AutoCleanupAges, previousDays));
            AutoCleanupStatus.IsVisible = true;
            Console.WriteLine($"Could not save cache cleanup interval: {ex.Message}");
        }
    }

    private bool _restoringAutoCategories;

    private void SetAutoCategories(Kind categories)
    {
        _restoringAutoCategories = true;
        AutoImages.IsChecked = categories.HasFlag(Kind.Images);
        AutoVersions.IsChecked = categories.HasFlag(Kind.Versions);
        AutoTranslations.IsChecked = categories.HasFlag(Kind.Translations);
        AutoCurseForgeSearch.IsChecked = categories.HasFlag(Kind.CurseForgeSearch);
        AutoPackages.IsChecked = categories.HasFlag(Kind.GamePackages);
        _restoringAutoCategories = false;
    }

    private void AutoCategories_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_restoringAutoCategories) return;

        var categories = Kind.None;
        if (AutoImages.IsChecked == true) categories |= Kind.Images;
        if (AutoVersions.IsChecked == true) categories |= Kind.Versions;
        if (AutoTranslations.IsChecked == true) categories |= Kind.Translations;
        if (AutoCurseForgeSearch.IsChecked == true) categories |= Kind.CurseForgeSearch;
        if (AutoPackages.IsChecked == true) categories |= Kind.GamePackages;

        var config = GlobalModel.Config;
        var previous = config.Data.CacheAutoCleanupCategories;
        if (categories == previous) return;

        config.Data.CacheAutoCleanupCategories = categories;
        try
        {
            config.Save();
            AutoCategoriesStatus.IsVisible = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            config.Data.CacheAutoCleanupCategories = previous;
            SetAutoCategories(previous);
            AutoCategoriesStatus.IsVisible = true;
            Console.WriteLine($"Could not save automatic cache cleanup categories: {ex.Message}");
        }
    }

    private async void Refresh_OnClick(object? sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_busy) return;
        SetBusy(true);
        Status.Text = Localizer.Get(Key + "Scanning");
        Status.IsVisible = true;
        try
        {
            await RefreshPreviewAsync();
            Status.Text = string.Empty;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not scan launcher caches: {ex}");
            _preview = null;
            Status.Text = Localizer.Get(Key + "Failed");
        }
        finally
        {
            SetBusy(false);
        }
    }

    internal static void RefreshOne(string path) => _ = StorageRefresh.InstanceAsync(path);
    internal static void InstanceDeleted(string path, SharedAssetStorage.Preview? assets = null) =>
        _ = StorageRefresh.InstanceAsync(path, true, assets);

    private void Clear_OnClick(object? sender, RoutedEventArgs e) => ShowCleanup(Kind.None);

    private async void ShowCleanup(Kind initial)
    {
        if (_busy || _summary == null) return;
        // A persisted summary contains no file names. Obtain a live list before showing the dialog.
        if (_preview == null) await RefreshAsync();
        if (!IsLoaded || _preview is not { } preview || LauncherBreakdown.DataContext is not StorageBreakdown breakdown) return;

        DialogHost.Show(new DialogInfo
        {
            Title = Localizer.Get(Key + "Clear"),
            Content = new DialogCacheCleanupContent(breakdown, initial, selected => _ = ClearAsync(preview, selected))
        });
    }

    private async Task ClearAsync(CacheManagement.Preview preview, IReadOnlySet<Kind> selected)
    {
        if (_busy || selected.Count == 0 || !ReferenceEquals(_preview, preview)) return;
        SetBusy(true);
        try
        {
            var roots = CurrentRoots();
            var result = await Task.Run(() => CacheManagement.Clear(preview, selected, roots));
            var message = Localizer.Get(Key + "Result", result.RemovedFiles, SizeHelper.FormatBytes(result.RemovedBytes),
                result.SkippedFiles);
            if (result.PackagesBusy) message += "\n" + Localizer.Get(Key + "PackagesBusy");
            if (!result.IndexUpdated) message += "\n" + Localizer.Get(Key + "IndexFailed");
            Status.Text = message;
            await RefreshPreviewAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not clean launcher caches: {ex}");
            _preview = null;
            Status.Text = Localizer.Get(Key + "Failed");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RefreshPreviewAsync()
    {
        var roots = CurrentRoots();
        var key = StorageScanCache.LauncherKey(roots);
        var gate = StorageRefresh.Gate(key);
        await gate.WaitAsync();
        try
        {
            var preview = await Task.Run(() => CacheManagement.Scan(roots));
            var summary = StorageRefresh.Summarize(preview);
            _preview = preview;
            ShowSummary(summary);
            SaveWarning.IsVisible = !await StorageScanCache.SaveAsync(key, summary);
        }
        finally { gate.Release(); }
    }

    private void ShowSummary(StorageScanCache.Launcher summary)
    {
        _summary = summary;
        var breakdown = new StorageBreakdown(summary) { Open = slice => ShowCleanup(slice.Category) };
        var size = SizeHelper.FormatBytes(breakdown.Slices.Sum(slice => slice.Bytes));
        LauncherSize.Text = summary.UnavailableFolders == 0 ? size : Localizer.Get(Key + "InstalledPartial", size);
        LauncherBreakdown.DataContext = breakdown;
        ScanNote.Text = summary.UnavailableFolders == 0 ? string.Empty
            : Localizer.Get(Key + "FoldersSkipped", summary.UnavailableFolders);
    }

    internal static string ScanTime(DateTimeOffset? time) => time == null ? Localizer.Get(Key + "NotScanned")
        : Localizer.Get(Key + "LastScan", time.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss"));

    private static string[] CurrentRoots() =>
        GlobalModel.Config.Data.GameFolders.Select(x => x.GameFolderPath).ToArray();

    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (!busy) LastScanTime.Text = ScanTime(_summary?.ScannedAt);
        StartScanCard.IsVisible = !busy && _summary == null;
        RefreshButton.IsEnabled = !busy;
        RefreshButton.IsVisible = ClearButton.IsVisible = _summary != null;
        LauncherSize.IsVisible = LauncherBreakdown.IsVisible = _summary != null;
        LauncherBreakdown.IsEnabled = ClearButton.IsEnabled = !busy && _summary != null;
        ScanNote.IsVisible = _summary?.UnavailableFolders > 0;
        Status.IsVisible = !string.IsNullOrEmpty(Status.Text);
    }
}
