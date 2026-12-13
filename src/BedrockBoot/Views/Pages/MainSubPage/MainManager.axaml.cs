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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.TaskItem;
using BedrockBoot.Standard.Core;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Pages.MainSubPage;

public partial class MainManager : BedrockBootPage
{
    private FileSystemWatcher? _configWatcher;

    // 用于 FileSystemWatcher 的防抖
    private CancellationTokenSource? _watcherDebounceCts;
    private string SearchKey = "";

    public MainManager()
    {
        Instance = this;
        InitializeComponent();

        UpdateUI();

#if RELEASE
        ImportGameBtn.IsVisible = BedrockBoot.Models.Global.GlobalModel.FunctionOption.IsEnableImportGamePack;
#endif
    }

    private static I18nManager i18n => I18nManager.Instance;

    public bool IsEditMode { get; set; }
    public static MainManager Instance { get; private set; }

    /// <summary>
    ///     版本目录发生变化（如游戏安装完成）时由后台流程调用：页面正在显示则立即重建版本列表。
    ///     页面未显示时直接跳过——下次导航会通过 Activator 重新创建页面并读取最新数据。
    /// </summary>
    /// <returns>是否执行了刷新（页面不在显示中则为 false，调用方可转而刷新其它入口）。</returns>
    public static bool RefreshVersionListIfVisible()
    {
        var instance = Instance;
        if (instance == null || instance.VisualRoot == null) return false;

        if (Dispatcher.UIThread.CheckAccess())
            SafeUpdateGameList(instance);
        else
            Dispatcher.UIThread.Post(() => SafeUpdateGameList(instance));

        return true;
    }

    /// <summary>
    ///     版本目录内容变化（安装完成、删除实例、导入版本等）后统一走这里：
    ///     实例管理页正在显示则由它重建列表，否则刷新主页的版本下拉。
    /// </summary>
    public static void RefreshVersionLists()
    {
        if (RefreshVersionListIfVisible()) return;

        Models.Global.GlobalModel.MainPageUpdateInstance?.Invoke();
    }

    /// <summary>
    ///     UpdateGameList 会读磁盘，异常若在 Dispatcher 回调里抛出就是未处理异常，
    ///     这里吞掉并记录，避免因为刷新失败把整个外壳带崩。
    /// </summary>
    private static void SafeUpdateGameList(MainManager instance)
    {
        try
        {
            instance.UpdateGameList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"刷新实例列表失败: {ex.Message}");
        }
    }

    private void InitializeConfigWatcher()
    {
        CleanupConfigWatcher();

        try
        {
            var folders = GlobalModel.Config.Data.GameFolders;
            if (folders.Count == 0) return;

            var currentFolder = folders[GlobalModel.Config.Data.GameFolderSelIndex];
            var gameFolderPath = currentFolder.GameFolderPath;

            if (!Directory.Exists(gameFolderPath)) return;

            _configWatcher = new FileSystemWatcher
            {
                Path = gameFolderPath,
                Filter = "config.json",
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
                IncludeSubdirectories = true
            };

            _configWatcher.Changed += OnConfigFileChanged;
            // 新装/导入的版本是「新建」config.json，只监听 Changed 会漏掉
            _configWatcher.Created += OnConfigFileChanged;
            _configWatcher.Renamed += OnConfigFileChanged;
            _configWatcher.Deleted += OnConfigFileChanged;
            _configWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Config Watcher Init Failed: {ex.Message}");
        }
    }

    private void CleanupConfigWatcher()
    {
        if (_configWatcher != null)
        {
            _configWatcher.EnableRaisingEvents = false;
            _configWatcher.Changed -= OnConfigFileChanged;
            _configWatcher.Created -= OnConfigFileChanged;
            _configWatcher.Renamed -= OnConfigFileChanged;
            _configWatcher.Deleted -= OnConfigFileChanged;
            _configWatcher.Dispose();
            _configWatcher = null;
        }

        _watcherDebounceCts?.Cancel();
        _watcherDebounceCts?.Dispose();
        _watcherDebounceCts = null;
    }

    private async void OnConfigFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!e.FullPath.Contains("versions", StringComparison.OrdinalIgnoreCase))
            return;

        // 防抖逻辑：避免单次保存触发多次事件导致重复刷新
        _watcherDebounceCts?.Cancel();
        _watcherDebounceCts = new CancellationTokenSource();
        var token = _watcherDebounceCts.Token;

        try
        {
            await Task.Delay(300, token); // 等待 300ms
            if (!token.IsCancellationRequested) await Dispatcher.UIThread.InvokeAsync(UpdateGameList);
        }
        catch (TaskCanceledException)
        {
            /* 任务被取消，正常忽略 */
        }
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        CleanupConfigWatcher();
    }

    public void UpdateUI()
    {
        IsEditMode = false;
        try
        {
            var folders = GlobalModel.Config.Data.GameFolders;
            var hasFolders = folders.Count > 0;

            FolderList.IsVisible = hasFolders;
            FolderNull.IsVisible = !hasFolders;

            FolderList.SelectedIndex = -1;
            FolderList.Items.Clear();

            // 批量生成 Folder 项
            var folderItems = new List<ListBoxItem>(folders.Count);
            foreach (var folder in folders)
                folderItems.Add(new ListBoxItem
                {
                    Content = new GameFolderItem(folder),
                    VerticalAlignment = VerticalAlignment.Center
                });

            // 一次性分配数据，减少 UI 重绘
            if (folderItems.Count > 0)
            {
                // 如果是 Avalonia 11，推荐使用 ItemsSource = folderItems，若兼容旧版可用  或循环 Add
                foreach (var item in folderItems) FolderList.Items.Add(item);

                FolderList.SelectedIndex = folders.Count == 1 ? 0 : GlobalModel.Config.Data.GameFolderSelIndex;
                SyncFilterFromFolder();
            }

            InitializeConfigWatcher();
            UpdateGameList();
        }
        finally
        {
            IsEditMode = true;
        }
    }

    public void UpdateGameList()
    {
        IsEditMode = false;
        try
        {
            var configData = GlobalModel.Config.Data;

            if (configData.GameFolders.Count == 0)
            {
                ShowNoGamesUI(true);
                return;
            }

            if (configData.GameFolderSelIndex < 0 || configData.GameFolderSelIndex >= configData.GameFolders.Count)
            {
                configData.GameFolderSelIndex = 0;
                GlobalModel.Config.Save();
            }

            var currentFolder = configData.GameFolders[configData.GameFolderSelIndex];
            var versionsPath = Path.Combine(currentFolder.GameFolderPath, GameInfoHelper.GetGameFolderRootName(currentFolder.GameFolderPath));

            if (currentFolder.GameFolderType != GameFolderType.PCLSE && !Directory.Exists(versionsPath))
            {
                ShowNoGamesUI(false);
                return;
            }

            GamesLoad.IsVisible = true;
            GamesNull.IsVisible = false;
            GameScro.IsVisible = false;

            var filter = currentFolder.GameFolderFilter;
            var hasSearchKey = !string.IsNullOrEmpty(SearchKey);

            var versionConfigs = GameInfoHelper.GetVersionConfigs(currentFolder.GameFolderPath);
            var filteredConfigs = new List<VersionConfig>(versionConfigs.Count);

            foreach (var info in versionConfigs)
            {
                var vInfo = info?.Info;
                if (string.IsNullOrEmpty(vInfo?.VersionName) || string.IsNullOrEmpty(vInfo?.Version))
                    continue;

                if (hasSearchKey &&
                    !vInfo.VersionName.Contains(SearchKey, StringComparison.OrdinalIgnoreCase) &&
                    !vInfo.Version.Contains(SearchKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (filter == GameFolderFilterType.Release && vInfo.VersionType != MinecraftGameTypeVersion.Release)
                    continue;

                if (filter == GameFolderFilterType.Preview && vInfo.VersionType != MinecraftGameTypeVersion.Preview)
                    continue;

                filteredConfigs.Add(info!);
            }

            if (filter == GameFolderFilterType.PlayTimeAsc)
                filteredConfigs.Sort((a, b) => a.PlayerData.TotalPlayTime.CompareTo(b.PlayerData.TotalPlayTime));
            else if (filter == GameFolderFilterType.PlayTimeDesc)
                filteredConfigs.Sort((a, b) => -a.PlayerData.TotalPlayTime.CompareTo(b.PlayerData.TotalPlayTime));

            var gameItems = new List<Avalonia.Controls.Control>(filteredConfigs.Count);
            foreach (var config in filteredConfigs)
                gameItems.Add(new GameItem(config));

            GameScro.ItemsSource = null;

            if (gameItems.Count > 0)
            {
                GameScro.ItemsSource = gameItems;
                GamesLoad.IsVisible = false;
                GameScro.IsVisible = true;
                GamesNull.IsVisible = false;
            }
            else
            {
                GamesLoad.IsVisible = false;
                GameScro.IsVisible = false;
                GamesNull.IsVisible = true;
            }
        }
        finally
        {
            IsEditMode = true;
            Models.Global.GlobalModel.MainPageUpdateInstance?.Invoke();
        }
    }

    private void ShowNoGamesUI(bool isNullBecauseNoFolder)
    {
        GamesLoad.IsVisible = false;
        GameScro.IsVisible = false;
        GamesNull.IsVisible = true;
    }

    private void AddFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogAddGameFolderContent();

        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Setting.Game.Folders.Dialog.Add.Title"],
            Content = dialog,
            CloseButtonText = i18n["Setting.Game.Folders.Dialog.Add.Action"],
            SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
            PrimaryButtonText = i18n["Setting.Game.Folders.Dialog.Add.ImportOther"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () =>
            {
                if (!Directory.Exists(dialog.FolderPath)) return;

                var name = string.IsNullOrEmpty(dialog.FolderName)
                    ? Path.GetFileName(Path.GetDirectoryName(dialog.FolderPath))
                    : dialog.FolderName;

                GlobalModel.Config.Data.GameFolders.Add(new GameFolderInfo
                {
                    GameFolderPath = dialog.FolderPath,
                    GameFolderName = name ?? "Unknown Folder"
                });
                GlobalModel.Config.Save();
                UpdateUI();
            },
            PrimaryAction = () =>
            {
                Models.Global.GlobalModel.MainWindow.OpenDraw(new DrawImportOtherLauncherContent(),
                    i18n["Setting.Game.Folders.Draw.Import.Title"]);
            }
        });
    }

    private void FolderList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEditMode)
        {
            var oldIndex = GlobalModel.Config.Data.GameFolderSelIndex;
            if (oldIndex >= 0 && oldIndex < GlobalModel.Config.Data.GameFolders.Count)
                SaveFilterToFolder(GlobalModel.Config.Data.GameFolders[oldIndex]);

            SearchBox.Text = "";
            SearchKey = "";

            GlobalModel.Config.Data.GameFolderSelIndex = FolderList.SelectedIndex;
            SyncFilterFromFolder();
            GlobalModel.Config.Save();
            InitializeConfigWatcher();
            UpdateGameList();
            PlatformCore.JumpList!.ConfigureJumpList();
        }
    }

    private void SaveFilterToFolder(GameFolderInfo folder)
    {
        if (GameFilterSel?.SelectedItem is ComboBoxItem { Tag: { } tag } &&
            Enum.TryParse<GameFolderFilterType>(tag.ToString(), out var parsed))
            folder.GameFolderFilter = parsed;
    }

    private void SyncFilterFromFolder()
    {
        var configData = GlobalModel.Config.Data;
        if (configData.GameFolderSelIndex < 0 || configData.GameFolderSelIndex >= configData.GameFolders.Count)
            return;

        var folder = configData.GameFolders[configData.GameFolderSelIndex];
        var tagName = folder.GameFolderFilter.ToString();

        for (var i = 0; i < GameFilterSel.Items.Count; i++)
        {
            if (GameFilterSel.Items[i] is ComboBoxItem item && item.Tag?.ToString() == tagName)
            {
                GameFilterSel.SelectedIndex = i;
                break;
            }
        }
    }

    private void ImportGameBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogImportGameContent();

        DialogHost.Show(new DialogInfo
        {
            Title = i18n["MainPage.Manager.Import.Title"],
            Content = dialog,
            CloseButtonText = i18n["MainPage.Manager.Import.Action"],
            SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () =>
            {
                var packPath = dialog.PackFile;
                var installFolder = dialog.PackInstallFolder;
                var installName = dialog.PackInstallName;

                if (string.IsNullOrEmpty(packPath) || !File.Exists(packPath))
                {
                    ShowErrorNotice(string.Format(i18n["MainPage.Manager.Import.Error.Pack"], packPath));
                    return;
                }

                if (string.IsNullOrEmpty(installFolder) || !Directory.Exists(installFolder))
                {
                    ShowErrorNotice(string.Format(i18n["MainPage.Manager.Import.Error.Folder"], installFolder));
                    return;
                }

                if (string.IsNullOrEmpty(installName))
                {
                    ShowErrorNotice(i18n["MainPage.Manager.Import.Error.Name"]);
                    return;
                }

                TaskImportGamePackItem.Install(packPath, installFolder, installName, dialog.GameType,
                    dialog.DontKnowGameType);
            }
        });
    }

    private void SearchBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        SearchKey = SearchBox.Text?.Trim() ?? "";
        UpdateGameList();
    }

    private void GameFilterSel_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEditMode)
        {
            var configData = GlobalModel.Config.Data;
            if (configData.GameFolderSelIndex < 0 || configData.GameFolderSelIndex >= configData.GameFolders.Count)
                return;

            if (GameFilterSel?.SelectedItem is ComboBoxItem { Tag: { } tag } &&
                Enum.TryParse<GameFolderFilterType>(tag.ToString(), out var parsed))
                configData.GameFolders[configData.GameFolderSelIndex].GameFolderFilter = parsed;

            UpdateGameList();
        }
    }

    private async void ImportIntegrationPackBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = i18n["MainPage.Manager.Integration.Picker.Title"],
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(i18n["MainPage.Manager.Integration.Picker.Type"])
                {
                    Patterns = new[] { "*.mcpint" }
                }
            }
        });

        if (files is { Count: >= 1 })
        {
            var filePath = files[0].Path.LocalPath;
            if (File.Exists(filePath))
            {
                var body = new DialogAddGameInstanceConfigContent(filePath);
                DialogHost.Show(new DialogInfo
                {
                    Title = i18n["MainPage.Manager.Integration.Dialog.Title"],
                    Content = body,
                    CloseButtonText = i18n["MainPage.Manager.Integration.Dialog.Action"],
                    SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
                    CloseAction = () =>
                    {
                        if (string.IsNullOrEmpty(body.GameInstallFolder) || string.IsNullOrEmpty(body.GameInstallName))
                            return;

                        TaskImportIntegrationPackItem.Install(filePath, body.GameInstallFolder, body.GameInstallName);
                    }
                });
            }
        }
    }

    private void ShowErrorNotice(string message)
    {
        Models.Global.GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = i18n["MainWindow.Dialog.Error.Title"],
            Message = message,
            NoticeType = NoticeType.Info
        });
    }
}