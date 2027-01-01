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
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Integration;
using BedrockBoot.Service.Download;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DialogContent.Install;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.Helper;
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
    // 搜索框防抖：连续输入只发起最后一次扫描
    private DispatcherTimer? _searchDebounce;

    /// <summary>刷新代号：并发触发多次刷新时，只有最新一次的扫描结果允许上屏。</summary>
    private int _listGeneration;

    private string SearchKey = "";

    public MainManager() : this(null)
    {
        Instance = this;
        UpdateUI();

#if RELEASE
        ImportGameBtn.IsVisible = BedrockBoot.Models.Global.GlobalModel.FunctionOption.IsEnableImportGamePack;
#endif
    }

    internal MainManager(IReadOnlyList<VersionConfig>? initialGames)
    {
        InitializeComponent();
        if (initialGames != null) ShowGameList(initialGames, animate: false);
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
            var gameFolderPath = GameInfoHelper.ResolveGamePath(currentFolder.GameFolderPath);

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

        // 实例正在由启动器删除时忽略 config.json 变更，避免删除中途触发列表扫描或重建配置。
        if (GameInfoHelper.IsPathInsideDeletingInstance(e.FullPath))
            return;

        // 防抖逻辑：避免单次保存触发多次事件导致重复刷新
        _watcherDebounceCts?.Cancel();
        _watcherDebounceCts = new CancellationTokenSource();
        var token = _watcherDebounceCts.Token;

        try
        {
            await Task.Delay(300, token); // 等待 300ms
            if (!token.IsCancellationRequested) await Dispatcher.UIThread.InvokeAsync(() => UpdateGameList());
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
                    Margin = new(0,0,0,4),
                    VerticalAlignment = VerticalAlignment.Center
                });

            // 一次性分配数据，减少 UI 重绘
            if (folderItems.Count > 0)
            {
                // 如果是 Avalonia 11，推荐使用 ItemsSource = folderItems，若兼容旧版可用  或循环 Add
                foreach (var item in folderItems) FolderList.Items.Add(item);

                // 索引越界（删除目录后残留的旧值）时先收敛配置再选中，
                // 保证左侧目录列表的高亮和后面 UpdateGameList 实际使用的目录一致
                if (GlobalModel.Config.Data.GameFolderSelIndex < 0 ||
                    GlobalModel.Config.Data.GameFolderSelIndex >= folders.Count)
                {
                    GlobalModel.Config.Data.GameFolderSelIndex = 0;
                    GlobalModel.Config.Save();
                }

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

    public void UpdateGameList(bool syncHomepage = true) => UpdateGameList(syncHomepage, animate: false);

    private void UpdateGameList(bool syncHomepage, bool animate)
    {
        // 扫描放后台：搜索、筛选、目录切换、文件监视都汇聚到这条入口，
        // 同步全盘扫描会把 UI 线程卡到扫描结束（打字一个键卡一次）。
        var generation = ++_listGeneration;

        var configData = GlobalModel.Config.Data;

        if (configData.GameFolders.Count == 0)
        {
            ShowGameList([], animate);
            return;
        }

        if (configData.GameFolderSelIndex < 0 || configData.GameFolderSelIndex >= configData.GameFolders.Count)
        {
            configData.GameFolderSelIndex = 0;
            GlobalModel.Config.Save();
        }

        var currentFolder = configData.GameFolders[configData.GameFolderSelIndex];
        var filter = currentFolder.GameFolderFilter;
        var hasSearchKey = !string.IsNullOrEmpty(SearchKey);
        var searchKey = SearchKey;

        GamesLoad.IsVisible = true;
        GameScro.IsVisible = false;
        GamesNull.IsVisible = false;

        Task.Run(async () =>
        {
            try
            {
                var versionConfigs = await GameInfoHelper.GetVersionConfigsAsync(currentFolder.GameFolderPath);
                var filteredConfigs = new List<VersionConfig>(versionConfigs.Count);

                foreach (var info in versionConfigs)
                {
                    var vInfo = info?.Info;
                    if (string.IsNullOrEmpty(vInfo?.VersionName) || string.IsNullOrEmpty(vInfo?.Version))
                        continue;

                    if (hasSearchKey &&
                        !vInfo.VersionName.Contains(searchKey, StringComparison.OrdinalIgnoreCase) &&
                        !vInfo.Version.Contains(searchKey, StringComparison.OrdinalIgnoreCase))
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

                Dispatcher.UIThread.Post(() => ApplyGameList(generation, filteredConfigs, syncHomepage, animate));
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"扫描实例列表失败: {ex.Message}");
                Dispatcher.UIThread.Post(() => ApplyGameList(generation, null, syncHomepage, animate: false));
            }
        });
    }

    /// <summary>
    ///     把一代扫描结果应用到列表。传 <c>null</c> 表示扫描失败，保留当前内容只关掉加载态；
    ///     代号不是最新的直接丢弃，避免旧结果盖回新结果。
    ///     <paramref name="syncHomepage" />：搜索/筛选只重排本页列表，不需要联动主页下拉。
    /// </summary>
    private void ApplyGameList(int generation, List<VersionConfig>? filteredConfigs, bool syncHomepage, bool animate)
    {
        if (generation != _listGeneration) return; // 已被更新的刷新取代

        // 实例集合可能变了（安装/删除/导入/切目录），无论本次结果如何都让主页版本下拉跟进
        if (syncHomepage)
            Models.Global.GlobalModel.MainPageUpdateInstance?.Invoke();

        if (filteredConfigs == null)
        {
            GamesLoad.IsVisible = false;
            return;
        }

        ShowGameList(filteredConfigs, animate);
    }

    private void ShowGameList(IReadOnlyList<VersionConfig> games, bool animate)
    {
        // 只传数据；由虚拟面板按视口创建、复用模板中的 GameItem。
        GameScro.ItemsSource = games;
        var hasGames = games.Count > 0;
        GamesLoad.IsVisible = false;
        GameScro.IsVisible = hasGames;
        GamesNull.IsVisible = !hasGames;
        if (animate) UiMotion.Enter(hasGames ? GameScro : GamesNull);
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
            CloseAction = async () =>
            {
                var folder = dialog.GetNewFolder();
                if (folder == null || !GameFolderHelper.TryRegister(folder)) return;

                await GameFolderHelper.ShowBoundAsync(folder);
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

            _searchDebounce?.Stop();
            SearchKey = "";
            SearchBox.Text = "";

            GlobalModel.Config.Data.GameFolderSelIndex = FolderList.SelectedIndex;
            SyncFilterFromFolder();
            GlobalModel.Config.Save();
            InitializeConfigWatcher();
            UpdateGameList(syncHomepage: true, animate: true);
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
        // 切目录时程序清空搜索框，延迟送达的 TextChanged 不应覆盖该次刷新。
        var key = SearchBox.Text?.Trim() ?? "";
        if (key == SearchKey) return;
        SearchKey = key;

        // 防抖：停顿 200ms 才真正扫描，避免每个按键都发起一次全盘读取
        if (_searchDebounce == null)
        {
            _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _searchDebounce.Tick += (_, _) =>
            {
                _searchDebounce!.Stop();
                UpdateGameList(syncHomepage: false);
            };
        }

        // 先给"清空关键词"即时反馈，其余输入延迟扫描
        _searchDebounce.Stop();
        if (string.IsNullOrEmpty(SearchKey))
            UpdateGameList(syncHomepage: false);
        else
            _searchDebounce.Start();
    }

    private void GameFilterSel_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEditMode)
        {
            var configData = GlobalModel.Config.Data;
            if (configData.GameFolderSelIndex < 0 || configData.GameFolderSelIndex >= configData.GameFolders.Count)
                return;

            var folder = configData.GameFolders[configData.GameFolderSelIndex];
            if (GameFilterSel?.SelectedItem is not ComboBoxItem { Tag: { } tag } ||
                !Enum.TryParse<GameFolderFilterType>(tag.ToString(), out var parsed) ||
                folder.GameFolderFilter == parsed)
                return; // 切目录同步已记忆的筛选器时不再重复扫描

            folder.GameFolderFilter = parsed;

            // 过滤器是按目录记忆的，改动后必须落盘，否则重启/刷新就丢
            GlobalModel.Config.Save();

            // 本次扫描已包含当前搜索词，无需再由计时器发起第二次刷新。
            _searchDebounce?.Stop();
            UpdateGameList(syncHomepage: false, animate: true);
        }
    }

    private async void ImportIntegrationPackBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!DownloadPrerequisites.RequireGameDirectory() || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = i18n["MainPage.Manager.Integration.Picker.Title"], AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(i18n["MainPage.Manager.Integration.Picker.Type"]) { Patterns = ["*.mcpint"] }]
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            var preview = await Task.Run(() => IntegrationArchive.Preview(path));
            await ShowPackInstallAsync(path, preview);
        }
        catch (Exception ex) { ShowErrorNotice(ex.Message); }
    }

    internal static DialogInfo? CreateUnsupportedIntegrationPackDialog(IntegrationPreview preview)
    {
        if (!OperatingSystem.IsMacOS() || preview.Info.VersionInfo.BuildType != "UWP") return null;
        return new DialogInfo
        {
            Title = i18n["MainWindow.Dialog.UnsupportedSys.Title"],
            Content = new TextBlock
            {
                Text = string.Format(i18n["Pack.Isolation.UnsupportedBuildType"], "UWP"),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            },
            CloseButtonText = i18n["Shared.Action.Close"]
        };
    }

    private async Task ShowPackInstallAsync(string path, IntegrationPreview preview, IntegrationInstall? retry = null)
    {
        DialogGameInstallInfoContent? dialog = null;
        try
        {
            if (CreateUnsupportedIntegrationPackDialog(preview) is { } unsupported)
            {
                DialogHost.Show(unsupported);
                return;
            }

            var pack = new DialogAddGameInstanceConfigContent(preview);
            if (retry != null) pack.Restore(retry);
            dialog = new DialogGameInstallInfoContent();
            dialog.SetPackOptionsLoading(pack);
            DialogHost.Show(new DialogInfo
            {
                Title = i18n["Task.IntegrationPack.Notice.Title"], Content = dialog,
                CloseButtonText = i18n["MainPage.Manager.Integration.Dialog.Action"],
                SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
                AccountButton = DialogButtons.CloseButton,
                CloseAction = () =>
                {
                    if (pack.CreateRequest(path) is not { } request) return;
                    var url = dialog.SelectedSource?.Url ?? "";
                    var useCache = dialog.UsePack;
                    if (!useCache && url.Length == 0) return;
                    var build = dialog.BuildInfo;
                    TaskIntegrationPackItem.Install(request, build, url, useCache,
                        () => _ = ShowPackInstallAsync(path, preview, request));
                }
            });
            var info = await Task.Run(() => IntegrationInstaller.Resolve(VersionHelper.GetVersions(),
                preview.Info.VersionInfo, preview.Settings.GameChannel));
            dialog.SetPackBuild(info, retry != null);
            await dialog.LoadSourcesAsync(() => PlatformCore.GetPackageUrls(info));
        }
        catch (Exception ex)
        {
            if (dialog == null) ShowErrorNotice(ex.Message);
            else dialog.ShowSourceError(ex.Message);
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