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

    private bool _sourcesReady;

    public string InstanceName => InstallName.Text;

    public int SelectedFolderIndex => InstallFolder.SelectedIndex;

    public int SelectedSourceIndex => SourceSelBox.SelectedIndex;

    public bool UsePack => IsUsePackIns.IsChecked ?? false;

    public bool SourcesReady => _sourcesReady;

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

                var hasBestSourceSet = false;
                var itemList = new List<GameDownloadSourceItem>();

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    for (var i = 0; i < Sources.Count; i++)
                    {
                        var urlInfo = Sources[i];
                        var item = new GameDownloadSourceItem(urlInfo);
                        var currentIndex = i;

                        item.Pinged = index =>
                        {
                            if (!hasBestSourceSet)
                            {
                                hasBestSourceSet = true;
                                Dispatcher.UIThread.Invoke(() =>
                                {
                                    _sourcesReady = true;
                                    LoadRing.IsVisible = false;
                                    SourceSelBox.SelectedIndex = index;
                                });
                            }
                        };

                        itemList.Add(item);
                        SourceSelBox.Items.Add(new ListBoxItem()
                        {
                            Padding = new (8),
                            Content = item
                        });
                    }
                });

                for (var i = 0; i < itemList.Count; i++) itemList[i].OnPing(i);
            }
            catch (Exception ex)
            {
                await ShowErrorDialog($"{i18n["MainWindow.Dialog.Error.Title"]}: {ex.Message}");
            }
        });

        if (_preferredLeviLaminaVersion != null)
            _leviLaminaVersions = [_preferredLeviLaminaVersion];

        _ = PopulateLoadersAsync();
    }

    private async Task PopulateLoadersAsync()
    {
        foreach (var entry in LoadersManager.AllLoaders)
        {
            var isPreferredLoader = entry.Key == "levilamina" && _preferredLeviLaminaVersion != null;
            var enabled = isPreferredLoader || entry.Key == "preload.net" ||
                          await entry.AbleToInstallAsync(BuildInfo.ID);
            ModLoadersBox.Items.Add(new ItemViewItem
            {
                Content = new ModLoaderInstallItem(entry.Create()),
                Padding = new Thickness(12),
                Tag = entry.Key,
                IsEnabled = enabled
            });
            if (isPreferredLoader)
                ModLoadersBox.SelectedIndex = ModLoadersBox.Items.Count - 1;
            else if (ModLoadersBox.SelectedIndex < 0 && _preferredLeviLaminaVersion == null)
                ModLoadersBox.SelectedIndex = 0;
        }
    }

    private List<string> _leviLaminaVersions = new();

    /// <summary>用户选中的加载器注册键；null 表示走默认（不装加载器）。</summary>
    public string? SelectedLoaderKey =>
        (ModLoadersBox.SelectedItem as ItemViewItem)?.Tag as string;

    /// <summary>选中的 LeviLamina 版本；仅 SelectedLoaderKey == "levilamina" 时有意义。</summary>
    public string? SelectedLeviLaminaVersion =>
        LeviLaminaVersionChooseBox.SelectedItem as string;

    private void ModLoadersBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var isLevi = SelectedLoaderKey == "levilamina";
        ModLoaderVersionChoosePanel.IsVisible = isLevi;

        if (!isLevi) return;

        // 版本库还没取回来时先挂加载态，取回后在 UI 线程补填
        if (_leviLaminaVersions.Count == 0)
        {
            LeviLaminaVersionChooseBox.IsEnabled = false;
            Task.Run(async () =>
            {
                try
                {
                    var database = await LeviLaminaVersionDb.FetchAsync();
                    _leviLaminaVersions = database?.GetLeviLaminaVersions(BuildInfo.ID) ?? [];
                }
                catch
                {
                    _leviLaminaVersions = new List<string>();
                }

                await Dispatcher.UIThread.InvokeAsync(FillLeviLaminaVersions);
            });
        }
        else
        {
            FillLeviLaminaVersions();
        }
    }

    private void FillLeviLaminaVersions()
    {
        LeviLaminaVersionChooseBox.Items.Clear();
        foreach (var version in _leviLaminaVersions)
            LeviLaminaVersionChooseBox.Items.Add(version);

        if (_preferredLeviLaminaVersion != null && _leviLaminaVersions.Contains(_preferredLeviLaminaVersion))
            LeviLaminaVersionChooseBox.SelectedItem = _preferredLeviLaminaVersion;
        else
            LeviLaminaVersionChooseBox.SelectedIndex = _leviLaminaVersions.Count > 0 ? 0 : -1;
        LeviLaminaVersionChooseBox.IsEnabled = _leviLaminaVersions.Count > 0;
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

            if (SourceSelBox.SelectedIndex < 0 || SourceSelBox.SelectedIndex >= Sources.Count)
            {
                ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.NoValidSource"]);
                return;
            }

            var selectedSource = Sources[SourceSelBox.SelectedIndex];
            if (selectedSource == null || string.IsNullOrEmpty(selectedSource.Url))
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

        string selectedUrl = null;
        if (Sources != null &&
            SourceSelBox.SelectedIndex >= 0 &&
            SourceSelBox.SelectedIndex < Sources.Count)
        {
            selectedUrl = Sources[SourceSelBox.SelectedIndex].Url;
        }

        TaskDownloadGameItem.Install(
            BuildInfo,
            selectedUrl,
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