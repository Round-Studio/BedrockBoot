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
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockBoot.Views.TaskItem;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Helper;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;

public partial class DirectoryStorageSettings : ISettingPage
{
    private const string Key = "Settings.Universal.Cache.";
    private IReadOnlyList<InstalledGameStorage.Entry> _instances = Array.Empty<InstalledGameStorage.Entry>();

    private readonly GameDirectoryStorageCard? _card;

    public DirectoryStorageSettings()
    {
        InitializeComponent();
        StorageSort.SelectionChanged += (_, _) =>
        {
            var field = (StorageSortField)StorageSort.SelectedIndex;
            var direction = field is StorageSortField.Duration or StorageSortField.LastPlayed ? 1 : 0;
            if (StorageDirection.SelectedIndex == direction) SortInstalledRows();
            else StorageDirection.SelectedIndex = direction;
        };
        StorageDirection.SelectionChanged += (_, _) => SortInstalledRows();
    }

    internal DirectoryStorageSettings(CacheSettings overview, GameDirectoryStorageCard card) : this()
    {
        _card = card;
        FolderName.Text = card.DisplayName;
        FolderPath.Text = card.Root;
        FolderPath.IsVisible = card.DisplayName != card.Root;
        BreadcrumbItem =
        [
            new() { ItemName = "Setting.Universal.Breadcrumb.Root",
                ItemClickAction = _ => MainSettingPage.NavigateTo(new SettingUniversal()) },
            new() { ItemName = Key + "Title",
                ItemClickAction = _ => MainSettingPage.NavigateTo(overview) },
            new() { ItemName = Key + "ManageFiles" }
        ];

        Loaded += (_, _) =>
        {
            card.ReportChanged += OnReportChanged;
            OnReportChanged();
        };
        Unloaded += (_, _) => card.ReportChanged -= OnReportChanged;
    }

    private void OnReportChanged()
    {
        if (_card?.IsUpdating == true)
        {
            CleanUnusedCard.IsEnabled = false;
            return;
        }
        if (_card?.Report is { } report)
        {
            ShowReport(report);
            return;
        }
        ShowAssets(null);
        InstalledStatus.Text = Localizer.Get(Key + "InstalledFailed");
        InstalledStatus.IsVisible = true;
    }

    private SharedAssetStorage.Preview? _preview;

    private async void CleanUnused_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_card == null || _card.IsUpdating) return;
        if (_card.UnusedCount > 0 && _preview is { Unused.Count: 0 })
        {
            // Cached totals are for display. Build a current candidate list for confirmation.
            await _card.RefreshAssetsAsync();
        }
        if (!IsLoaded || _card.IsUpdating || _preview is not { Unused.Count: > 0 } preview ||
            TaskCleanSharedAssetsItem.IsRunning(preview.Root)) return;
        ConfirmCleanup(preview, () => IsLoaded && _card.IsUpdating == false && ReferenceEquals(preview, _preview),
            () => CleanUnusedCard.IsEnabled = false);
    }

    internal static void ConfirmCleanup(SharedAssetStorage.Preview preview, Func<bool>? current = null, Action? started = null)
    {
        if (GameDirectoryStorageCard.AssetWarning(preview).Length > 0 || preview.Unused.Count == 0) return;
        DialogHost.Show(new DialogInfo
        {
            Title = Localizer.Get(Key + "CleanUnused"),
            Content = new TextBlock
            {
                MaxWidth = 460,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Text = Localizer.Get(Key + "CleanUnusedConfirm", preview.Root, preview.Unused.Count,
                    SizeHelper.FormatBytes(preview.UnusedBytes))
            },
            CloseButtonText = Localizer.Get("MainWindow.Common.Cancel"),
            PrimaryButtonText = Localizer.Get(Key + "CleanBackground"),
            PrimaryAction = () =>
            {
                if (current?.Invoke() == false || TaskCleanSharedAssetsItem.IsRunning(preview.Root)) return;
                started?.Invoke();
                _ = TaskCleanSharedAssetsItem.StartAsync(preview);
            }
        });
    }

    private void ShowReport(InstalledGameStorage.Report report)
    {
        ShowAssets(report.Assets);
        if (_instances.Count == 0 || !ReferenceEquals(_instances, report.Instances)) ShowInstances(report.Instances);
    }

    private void ShowAssets(SharedAssetStorage.Preview? assets)
    {
        _preview = assets;
        var count = _card?.UnusedCount ?? assets?.Unused.Count ?? 0;
        var warning = GameDirectoryStorageCard.AssetWarning(assets);
        SharedAssetsStatus.Text = warning.Length > 0 ? warning
            : assets?.TotalBytes > 0 && count == 0 ? Localizer.Get(Key + "NoUnusedAssets") : string.Empty;
        SharedAssetsStatus.IsVisible = !string.IsNullOrEmpty(SharedAssetsStatus.Text);
        CleanUnusedCard.IsVisible = assets != null && count > 0 && warning.Length == 0;
        if (CleanUnusedCard.IsVisible && assets != null)
        {
            CleanUnusedCard.IsEnabled = !TaskCleanSharedAssetsItem.IsRunning(assets.Root);
            var bytes = _card?.Report?.Total.UnusedAssetBytes ?? assets.UnusedBytes;
            CleanUnusedCard.Description = Localizer.Get(Key + "Amount", count, SizeHelper.FormatBytes(bytes));
        }
    }

    private void ShowInstances(IReadOnlyList<InstalledGameStorage.Entry> instances)
    {
        _instances = instances;
        StorageSortBar.IsVisible = InstalledRows.IsVisible = instances.Count > 0;
        InstalledStatus.Text = instances.Count == 0 ? Localizer.Get(Key + "InstalledEmpty") : string.Empty;
        InstalledStatus.IsVisible = instances.Count == 0;
        SortInstalledRows();
    }

    private void SortInstalledRows()
    {
        var sort = (StorageSortField)StorageSort.SelectedIndex;
        long? SortValue(InstalledGameStorage.Entry entry) => sort switch
        {
            StorageSortField.Installed => entry.InstalledUtc?.Ticks,
            StorageSortField.Duration => entry.PlayedSeconds,
            StorageSortField.LastPlayed => entry.LastPlayed?.ToUniversalTime().Ticks,
            _ => entry.Bytes
        };

        var knownFirst = _instances.OrderBy(entry => !SortValue(entry).HasValue);
        var ordered = StorageDirection.SelectedIndex == 1
            ? knownFirst.ThenBy(SortValue)
            : knownFirst.ThenByDescending(SortValue);
        InstalledRows.ItemsSource = ordered.ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.Path, CacheFiles.PathComparer).Select(entry =>
            {
                var size = SizeHelper.FormatBytes(entry.Bytes);
                var unknown = Localizer.Get(Key + "NoRecord");
                var duration = entry.PlayedSeconds is { } seconds
                    ? Localizer.Get(Key + "DurationValue", seconds / 3600, seconds / 60 % 60) : unknown;
                var icon = entry.IconInfo == null ? "avares://BedrockBoot/Assets/Icon/Logo/Grass.png"
                    : IconHelper.GetGameIconUrl(new VersionConfig { Info = entry.IconInfo });
                return new InstalledGameStorageRow(entry.Name, $"Minecraft {entry.Version} · {entry.BuildType}",
                    entry.Path, entry.Incomplete ? Localizer.Get(Key + "InstalledPartial", size) : size,
                    new StorageBreakdown(new(entry.GameBytes, entry.WorldBytes, entry.BackupBytes, entry.ResourceBytes,
                        entry.ModBytes, entry.ShaderBytes, entry.ScreenshotBytes, entry.CapeBytes), entry.Path, entry.ArkeEnabled)
                    { Open = slice => OpenSection(entry.Path, slice.Section) },
                    Localizer.Get(Key + (entry.IncludesShared ? "SpaceTotalShared" : "SpaceTotal")), icon, entry.InstalledUtc?.ToLocalTime().ToString("g") ?? unknown,
                    entry.LastPlayed?.ToLocalTime().ToString("g") ?? unknown, duration);
            }).ToArray();
    }

    private enum StorageSortField { Size, Installed, Duration, LastPlayed }

    private VersionConfig? ResolveInstance(string path)
    {
        if (_card == null || !GameInfoHelper.IsGameFolderRegistered(_card.Root) ||
            !StorageScanCache.IsInstancePath(GameInfoHelper.GetVersionsPath(_card.Root), path) ||
            !CacheFiles.IsPlainDirectory(path)) return null;
        return GameInfoHelper.GetVersionConfig(path);
    }

    private void FolderButton_OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is InstanceFolderButton button)
            button.ResolveInstance = () => button.DataContext is InstalledGameStorageRow row ? ResolveInstance(row.Path) : null;
    }

    private async void Icon_OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Image image) return;
        image.Source = null;
        if (image.DataContext is not InstalledGameStorageRow row) return;
        var bitmap = await IconHelper.LoadGameIconAsync(ImageLoader.Shared, image, row.Icon, 64);
        if (ReferenceEquals(image.DataContext, row)) image.Source = bitmap;
    }

    private void DeleteInstance_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: InstalledGameStorageRow row }) return;
        if (ResolveInstance(row.Path) is { } instance)
            BedrockBoot.Views.Pages.InstanceSubPage.DrawContent.InstanceControls.ConfirmDelete(instance, closeDrawer: false);
        else
        {
            InstalledStatus.Text = Localizer.Get(Key + "InstanceUnavailable");
            InstalledStatus.IsVisible = true;
        }
    }

    private void StorageSection_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: InstalledGameStorageRow row })
            OpenSection(row.Path, "Controls");
    }

    private void OpenSection(string path, string section)
    {
        if (section == "Backup")
        {
            DialogHost.Show(new DialogInfo
            {
                Title = Localizer.Get("LevelSettings.Root.Tab.Backup"),
                Content = Localizer.Get(Key + "BackupGuide"),
                CloseButtonText = Localizer.Get("Shared.Action.Confirm"),
                CloseAction = () => OpenInstance(path, "Save")
            });
            return;
        }
        OpenInstance(path, section);
    }

    private void OpenInstance(string path, string section)
    {
        try
        {
            var config = ResolveInstance(path);
            if (config != null)
            {
                var drawer = new DrawInstanceContent(config);
                if (!drawer.SelectSection(section))
                {
                    InstalledStatus.Text = Localizer.Get(Key + "ShaderUnavailable");
                    InstalledStatus.IsVisible = true;
                    return;
                }
                GlobalModel.MainWindow.OpenDraw(drawer,
                    $"{config.Info.VersionName} - {config.Info.Version}", "\uE713");
                return;
            }
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            Console.WriteLine($"Could not open instance settings: {ex.Message}");
        }
        InstalledStatus.Text = Localizer.Get(Key + "InstanceUnavailable");
        InstalledStatus.IsVisible = true;
    }
}

internal sealed record InstalledGameStorageRow(string Name, string VersionLabel, string Path, string SizeLabel,
    StorageBreakdown Breakdown, string TotalLabel, string Icon, string Installed, string LastPlayed, string Duration);
