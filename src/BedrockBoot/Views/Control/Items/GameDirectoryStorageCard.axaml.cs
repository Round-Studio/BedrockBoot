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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;
using Round.SDK.Helper;

namespace BedrockBoot.Views.Control.Items;

public partial class GameDirectoryStorageCard : UserControl
{
    private const string Key = "Settings.Universal.Cache.";
    private static readonly SemaphoreSlim Scans = new(2);
    private readonly string _root = string.Empty;
    private CancellationTokenSource? _scan;
    private InstalledGameStorage.Report? _report;
    private readonly CacheSettings? _overview;
    private SemaphoreSlim Updates => StorageRefresh.Gate(_versionsPath);
    private bool _modified;
    private bool _animateOnReturn;
    private int _animation;
    private int _pendingUpdates;
    private readonly string _versionsPath = string.Empty;
    private DateTimeOffset? _lastScan;
    private bool _initialized;
    private bool _restoring;
    internal int UnusedCount { get; private set; }

    internal string Root => _root;
    internal string DisplayName => FolderName.Text ?? _root;
    internal InstalledGameStorage.Report? Report => _report;
    internal bool IsUpdating => _pendingUpdates > 0;
    internal event Action? ReportChanged;

    public GameDirectoryStorageCard() => InitializeComponent();

    internal GameDirectoryStorageCard(string root, string name, CacheSettings overview, bool showDivider) : this()
    {
        DirectoryDivider.IsVisible = showDivider;
        _root = root;
        _versionsPath = GameInfoHelper.GetVersionsPath(root);
        _overview = overview;
        FolderName.Text = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(root) : name;
        if (string.IsNullOrWhiteSpace(FolderName.Text)) FolderName.Text = root;
        FolderPath.Text = root;
        FolderPath.IsVisible = FolderName.Text != root;
        Loaded += async (_, _) =>
        {
            if (_initialized)
            {
                UpdateButtons();
                PlayPendingAnimation();
                return;
            }
            _initialized = _restoring = true;
            await Updates.WaitAsync();
            try
            {
                var cached = await StorageScanCache.LoadGameAsync(_versionsPath);
                if (cached == null) return;
                _lastScan = cached.ScannedAt;
                _modified = cached.Modified;
                if (cached.Report.Assets?.Problem is { } problem)
                    Console.WriteLine($"[SharedAssetStorage] Cached scan {_lastScan:O} Root={_root} Reason={problem.Reason} Path={problem.Path}");
                ShowReport(cached.Report, cached.UnusedCount);
            }
            finally
            {
                Updates.Release();
                _restoring = false;
                UpdateButtons();
            }
        };
    }

    internal async Task RefreshAssetsAsync()
    {
        _pendingUpdates++;
        UpdateButtons();
        ReportChanged?.Invoke();
        try { await StorageRefresh.AssetsAsync(_root); }
        finally
        {
            _pendingUpdates--;
            UpdateButtons();
            ReportChanged?.Invoke();
        }
    }

    internal void StopScan() => _scan?.Cancel();

    private void Refresh_OnClick(object? sender, RoutedEventArgs e) => _ = ScanAsync();

    internal void ApplyUpdate(StorageScanCache.Game result, bool saved)
    {
        if (!CacheFiles.PathComparer.Equals(result.VersionsPath, _versionsPath)) return;
        _lastScan = result.ScannedAt;
        _modified = result.Modified;
        _animateOnReturn = result.Modified;
        ShowReport(result.Report, result.UnusedCount);
        SaveWarning.IsVisible = !saved;
        UpdateButtons();
        ReportChanged?.Invoke();
        PlayPendingAnimation();
    }

    private async void PlayPendingAnimation()
    {
        if (!_animateOnReturn || !IsLoaded || _report is not { Instances.Count: > 0 } || _scan != null) return;
        _animateOnReturn = false;
        var generation = ++_animation;
        var total = _report.Total;
        OverviewBreakdown.DataContext = new StorageBreakdown(new InstalledGameStorage.Overview(0, 0, 0, 0, 0, 0, 0, 0));
        for (var frame = 0; frame < 12; frame++)
        {
            if (generation != _animation) return;
            if (!IsLoaded)
            {
                _animateOnReturn = true;
                return;
            }
            OverviewBreakdown.Advance(total, 2d / (13 - frame));
            await Task.Delay(24);
        }
        if (generation == _animation) OverviewBreakdown.DataContext = new StorageBreakdown(total);
    }

    private async Task ScanAsync()
    {
        if (_scan != null || IsUpdating || _restoring) return;
        using var source = new CancellationTokenSource();
        _animation++;
        _animateOnReturn = false;
        _scan = source;
        var token = source.Token;
        UpdateButtons();
        await Updates.WaitAsync();
        InstalledStatus.IsVisible = false;
        OverviewCount.Text = Localizer.Get(Key + "InstalledScanning");
        var measured = new InstalledGameStorage.Overview(0, 0, 0, 0, 0, 0, 0, 0);
        OverviewSize.IsVisible = false;
        OverviewBreakdown.DataContext = new StorageBreakdown(measured);
        try
        {
            await Scans.WaitAsync(token);
            InstalledGameStorage.Report report;
            try
            {
                var work = Task.Run(() => InstalledGameStorage.Scan([_root], token, PathsList.ArchiveBackup,
                    IsolationCore.ExternalStorageFolders,
                    reportUsage: usage => Volatile.Write(ref measured, usage)), token);
                while (!work.IsCompleted && !token.IsCancellationRequested)
                {
                    OverviewBreakdown.Advance(Volatile.Read(ref measured), 0.24);
                    await Task.WhenAny(work, Task.Delay(32));
                }
                report = await work;
            }
            finally { Scans.Release(); }

            // Small directories may finish between frames. Ease each category into its measured width.
            for (var frame = 0; frame < 12 && report.Total.Bytes > 0; frame++)
            {
                if (token.IsCancellationRequested) return;
                OverviewBreakdown.Advance(report.Total, 2d / (13 - frame));
                await Task.Delay(24);
            }
            if (token.IsCancellationRequested) return;
            _modified = false;
            _lastScan = DateTimeOffset.UtcNow;
            await StoreReportAsync(report);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) ShowError(ex);
        }
        finally
        {
            Updates.Release();
            _scan = null;
            PlayPendingAnimation();
            if (token.IsCancellationRequested && _report != null) ShowReport(_report, UnusedCount);
            UpdateButtons();
        }
    }

    private async Task StoreReportAsync(InstalledGameStorage.Report report)
    {
        ShowReport(report);
        if (_lastScan is { } time)
            SaveWarning.IsVisible = !await StorageScanCache.SaveGameAsync(time, _versionsPath, report);
    }

    private void ShowError(Exception ex)
    {
        Console.WriteLine(ex);
        if (_report != null) ShowReport(_report, UnusedCount);
        else OverviewCount.Text = string.Empty;
        InstalledStatus.IsVisible = true;
        InstalledStatus.Text = Localizer.Get(Key + "InstalledFailed");
    }

    private void UpdateButtons()
    {
        if (_restoring) return;
        LastScanTime.Text = CacheSettings.ScanTime(_lastScan) + (_modified ? Localizer.Get(Key + "Modified") : string.Empty);
        StartScanCard.IsVisible = _report == null && _scan == null && !IsUpdating;
        RefreshInstalledButton.IsVisible = ManageFilesButton.IsVisible = _report != null;
        OverviewHeading.IsVisible = OverviewBreakdown.IsVisible = OverviewNote.IsVisible =
            _report?.Instances.Count > 0 || _scan != null;
        RefreshInstalledButton.IsEnabled = _scan == null && !IsUpdating;
        ManageFilesButton.IsEnabled = RefreshInstalledButton.IsEnabled && (_report?.Instances.Count > 0 || UnusedCount > 0);
    }

    internal static string AssetWarning(SharedAssetStorage.Preview? assets)
    {
        if (assets?.Problem is { } issue)
        {
            var key = issue.Reason switch
            {
                SharedAssetStorage.Issue.Busy => "AssetsBusy",
                SharedAssetStorage.Issue.Missing => "AssetIndexMissing",
                SharedAssetStorage.Issue.Invalid => "AssetIndexInvalid",
                SharedAssetStorage.Issue.Incomplete => "AssetsIncomplete",
                _ => "AssetIndexUnreadable"
            };
            return Localizer.Get(Key + key) + Environment.NewLine + issue.Path;
        }
        return assets is { ReferencesUnknown: true } ? Localizer.Get(Key + "ReferencesUnknown")
            : assets is { Incomplete: true } ? Localizer.Get(Key + "AssetsIncomplete") : string.Empty;
    }

    private void ShowReport(InstalledGameStorage.Report report, int? cachedUnusedCount = null)
    {
        _report = report;
        UnusedCount = cachedUnusedCount ?? report.Assets?.Unused.Count ?? 0;
        var issues = report.BackupIssues;
        var partial = report.UnavailableFolders > 0 || issues.MissingManifests > 0 || issues.InvalidManifests > 0 ||
                      report.Instances.Any(entry => entry.Incomplete);
        var total = SizeHelper.FormatBytes(report.Total.Bytes);
        OverviewSize.Text = partial ? Localizer.Get(Key + "InstalledPartial", total) : total;
        OverviewSize.IsVisible = true;
        OverviewCount.Text = Localizer.Get(Key + "InstanceCount", report.Instances.Count);
        OverviewBreakdown.DataContext = new StorageBreakdown(report.Total);
        var warnings = new List<string>();
        var warning = AssetWarning(report.Assets);
        if (warning.Length > 0) warnings.Add(warning);
        if (issues.MissingManifests > 0)
            warnings.Add(Localizer.Get(Key + "BackupManifestMissing", issues.MissingManifests));
        if (issues.InvalidManifests > 0)
            warnings.Add(Localizer.Get(Key + "BackupManifestInvalid", issues.InvalidManifests));
        var skipped = report.UnavailableFolders - (report.Assets?.Incomplete == true ? 1 : 0);
        if (skipped > 0) warnings.Add(Localizer.Get(Key + "InstalledSkipped", skipped));
        if (report.Instances.Count == 0) warnings.Add(Localizer.Get(Key + "InstalledEmpty"));
        InstalledStatus.Text = string.Join(Environment.NewLine, warnings);
        InstalledStatus.IsVisible = !string.IsNullOrEmpty(InstalledStatus.Text);
    }

    private void ManageFiles_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_report == null || _overview == null || !ManageFilesButton.IsEnabled) return;
        ManageFilesButton.IsEnabled = false;
        _overview.OpenDirectory(this);
    }
}
