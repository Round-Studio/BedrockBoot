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
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Pack.DllMods;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.TaskItem;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.View;
using BedrockBoot.Models.Helper;

namespace BedrockBoot.Views.DialogContent.Install;

public partial class DialogGameInstallInfoContent : UserControl
{
    public DialogGameInstallInfoContent()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // 小窗口下高度由弹窗外边距限制，左右间距保持不变。
        this.FindAncestorOfType<DialogBorder>()?.SetCurrentValue(MarginProperty, new Thickness(50, 30));
        // OnePointUI 的弹窗默认在外层接管滚轮。此处由左右两列独立滚动。
        this.FindAncestorOfType<ScrollViewer>()?.SetCurrentValue(
            ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
    }

    private readonly string? _preferredLeviLaminaVersion;

    public DialogGameInstallInfoContent(BuildInfo info) : this(info, null)
    {
    }

    internal DialogGameInstallInfoContent(BuildInfo info, string? preferredLeviLaminaVersion) : this()
    {
        BuildInfo = info;
        _preferredLeviLaminaVersion = preferredLeviLaminaVersion;
        UpdateUI();
    }

    private static I18nManager i18n => I18nManager.Instance;
    public List<GameDownloadUrlInfo>? Sources { get; set; }
    public BuildInfo BuildInfo { get; set; } = null!;

    private GameDownloadUrlInfo? SelectedSource => GameDownloadSourceItem.GetSelectedSource(SourceSelBox);

    public string InstanceName => InstallName.Text;

    public int SelectedFolderIndex => InstallFolder.SelectedIndex;

    public int SelectedSourceIndex => SelectedSource is { } source ? Sources?.IndexOf(source) ?? -1 : -1;

    public bool UsePack => IsUsePackIns.IsChecked ?? false;

    public bool SourcesReady => SelectedSource != null;

    public void UpdateUI()
    {
        InstallFolder.Items.Clear();
        var folders = GlobalModel.Config.Data.GameFolders;
        if (folders is { Count: > 0 })
        {
            foreach (var folder in folders)
                InstallFolder.Items.Add($"[{GameFolderHelper.GetDisplayName(folder)}] {GameFolderHelper.GetDisplayPath(folder)}");
            InstallFolder.SelectedIndex = Math.Clamp(GlobalModel.Config.Data.GameFolderSelIndex, 0, folders.Count - 1);
        }

        InstallName.Text = BuildInfo.Key;
        SourceSelBox.Items.Clear();
        FailedSources.IsVisible = false;
        LoadRing.IsVisible = true;

        CheckPack();

        Task.Run(async () =>
        {
            try
            {
                Sources = await PlatformCore.GetPackageUrls(BuildInfo);

                if (Sources == null || Sources.Count == 0)
                {
                    await ShowErrorDialog(i18n["Download.Draw.Error.NoUrl"]);
                    return;
                }

                await Dispatcher.UIThread.InvokeAsync(() => PopulateSourcesAsync(Sources));
            }
            catch (Exception ex)
            {
                await ShowErrorDialog($"{i18n["MainWindow.Dialog.Error.Title"]}: {ex.Message}");
            }
        });

        _ = PopulateLoadersAsync();
    }

    internal async Task PopulateSourcesAsync(List<GameDownloadUrlInfo> sources,
        Func<GameDownloadSourceItem, Task<bool>>? probe = null)
    {
        await GameDownloadSourceItem.PopulateAsync(SourceSelBox, sources, () => LoadRing.IsVisible = false,
            new Thickness(8), probe: probe, onFailure: count =>
            {
                FailedSourceCount.Text = count.ToString();
                FailedSources.IsVisible = true;
            });
        LoadRing.IsVisible = false;
    }

    private async Task PopulateLoadersAsync()
    {
        foreach (var entry in LoadersManager.AllLoaders)
        {
            var isLevi = entry.Key == "levilamina";
            var isPreferredLoader = isLevi && _preferredLeviLaminaVersion != null;
            var item = new ModLoaderInstallItem(entry.Create());
            bool enabled;
            if (isLevi)
            {
                List<string> versions = isPreferredLoader
                    ? [_preferredLeviLaminaVersion!]
                    : (await LeviLaminaVersionDb.FetchAsync())?.GetLeviLaminaVersions(BuildInfo.ID) ?? [];
                ConfigureLeviLamina(item, versions);
                enabled = versions.Count > 0;
            }
            else
            {
                enabled = entry.Key == "preload.net" || await entry.AbleToInstallAsync(BuildInfo.ID);
            }

            var row = new ItemViewItem
            {
                Content = item,
                Padding = new Thickness(12),
                Tag = entry.Key,
                IsEnabled = enabled
            };
            // 默认禁用样式会把整个卡片（含红色提示）降至 30% 不透明度。
            if (isLevi && !enabled) row.Opacity = 1;
            ModLoadersBox.Items.Add(row);
            if (isPreferredLoader)
                ModLoadersBox.SelectedIndex = ModLoadersBox.Items.Count - 1;
            else if (ModLoadersBox.SelectedIndex < 0 && _preferredLeviLaminaVersion == null)
                ModLoadersBox.SelectedIndex = 0;
        }
    }

    internal void ConfigureLeviLamina(ModLoaderInstallItem item, List<string> versions)
    {
        LeviLaminaVersionChooseBox.ItemsSource = versions;
        LeviLaminaVersionChooseBox.SelectedIndex = versions.Count > 0 ? 0 : -1;
        item.ShowVersion(LeviLaminaVersionChooseBox, i18n["Dialog.GameInstallInfo.NoAvailableVersion"]);
    }

    /// <summary>用户选中的加载器注册键；null 表示走默认（不装加载器）。</summary>
    public string? SelectedLoaderKey =>
        (ModLoadersBox.SelectedItem as ItemViewItem)?.Tag as string;

    /// <summary>选中的 LeviLamina 版本；仅 SelectedLoaderKey == "levilamina" 时有意义。</summary>
    public string? SelectedLeviLaminaVersion =>
        LeviLaminaVersionChooseBox.SelectedItem as string;

    private void ModLoadersBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ModLoaderVersionChoosePanel.IsVisible = SelectedLoaderKey == "levilamina";
    }

    private async Task ShowErrorDialog(string message)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            DialogHost.Show(new DialogInfo
            {
                Title = i18n["MainWindow.Dialog.Error.Title"],
                Content = message,
                CloseButtonText = i18n["MainWindow.Common.Confirm"],
                CloseAction = () => Models.Global.GlobalModel.MainWindow.CloseDraw()
            });
        });
    }

    public void ExecuteInstallTask()
    {
        if ((_preferredLeviLaminaVersion != null && SelectedLoaderKey == null) ||
            (SelectedLoaderKey == "levilamina" && SelectedLeviLaminaVersion == null))
        {
            ShowErrorDialogAsync(i18n["Download.Prerequisite.NoLevi.BuildUnavailable"]);
            return;
        }

        var usePack = UsePack;
        var hasLocalPack = usePack && HasAnyCachedPack();

        if (!hasLocalPack)
        {
            if (Sources == null || Sources.Count == 0)
            {
                ShowErrorDialogAsync(i18n["Download.Draw.Error.NoUrl"]);
                return;
            }

            if (SelectedSource is not { } selectedSource)
            {
                ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.NoValidSource"]);
                return;
            }

            if (string.IsNullOrEmpty(selectedSource.Url))
            {
                ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.InvalidSource"]);
                return;
            }
        }

        if (InstallFolder.SelectedIndex < 0 || InstallFolder.SelectedIndex >= InstallFolder.Items.Count)
        {
            ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.NoValidFolder"]);
            return;
        }

        var gameFolders = GlobalModel.Config.Data.GameFolders;
        if (gameFolders == null || InstallFolder.SelectedIndex >= gameFolders.Count)
        {
            ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.InvalidGameFolder"]);
            return;
        }

        var targetFolder = gameFolders[InstallFolder.SelectedIndex];
        if (targetFolder == null || string.IsNullOrEmpty(targetFolder.GameFolderPath))
        {
            ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.InvalidInstallPath"]);
            return;
        }

        var targetPath = targetFolder.GameFolderPath;

        try
        {
            Directory.CreateDirectory(GameInfoHelper.ResolveGamePath(targetPath));
        }
        catch (Exception ex)
        {
            ShowErrorDialogAsync(string.Format(I18nManager.Instance["UI.Dialog.Install.CreateFolderFailed"], ex.Message));
            return;
        }

        TaskDownloadGameItem.Install(
            BuildInfo,
            SelectedSource?.Url,
            usePack,
            targetPath,
            InstallName.Text,
            installedCallBack: null,
            installLeviLaminaVersion: SelectedLoaderKey == "levilamina"
                ? SelectedLeviLaminaVersion
                : null
        );
    }

    private async void ShowErrorDialogAsync(string message)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            DialogHost.Show(new DialogInfo
            {
                Title = i18n["MainWindow.Dialog.Error.Title"],
                Content = message,
                CloseButtonText = i18n["MainWindow.Common.Confirm"],
                CloseAction = () => Models.Global.GlobalModel.MainWindow?.CloseDraw()
            });
        });
    }

    private void IsUsePackIns_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        SourceGrid.IsVisible = IsUsePackIns.IsChecked != true;
    }

    private void InstallFolder_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (InstallFolder.SelectedIndex < 0) return;

        try
        {
            CheckPack();
        }
        catch
        {
        }
    }

    private bool HasAnyCachedPack()
    {
        var selectedFolder = GlobalModel.Config.Data.GameFolders
            .ElementAtOrDefault(InstallFolder.SelectedIndex);
        if (selectedFolder == null) return false;

        var packagePath = Path.Combine(GameInfoHelper.ResolveGamePath(selectedFolder.GameFolderPath),
            "version_save", $"{BuildInfo.ID}.insPack");
        if (File.Exists(packagePath)) return true;

        return Core.Models.Helper.GamePackageCacheIndex.Find(
            BuildInfo.ID, BuildInfo.BuildType.ToString()) != null;
    }

    private bool CheckPack()
    {
        var selectedFolder = GlobalModel.Config.Data.GameFolders
            .ElementAtOrDefault(InstallFolder.SelectedIndex);

        if (selectedFolder == null)
        {
            IsUsePackIns.IsChecked = false;
            IsUsePackIns.IsVisible = false;
            return false;
        }

        var hasPack = HasAnyCachedPack();
        IsUsePackIns.IsChecked = hasPack;
        IsUsePackIns.IsVisible = hasPack;

        return hasPack;
    }
}