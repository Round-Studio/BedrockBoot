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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models;
using BedrockBoot.Models.Account.Github;
using BedrockBoot.Models.Announcements;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Plugin;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.Pages.DownloadPage;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockBoot.Views.TaskItem;
using BedrockBoot.Views.Helper;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Navigation.SelectBar;
using Round.SDK.Entry.BedrockBoot;
using Round.SDK.Plugin.BedrockBoot.Register;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Core;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Views.Pages;

public partial class MainPage : UserControl
{
    public static MainPage Instance;
    private bool _isUpdatingGameList;

    /// <summary>最近一次扫描到的实例列表。选中项、启动、设置都从这份缓存取，
    /// 避免每次点击都在 UI 线程上全量重扫目录。</summary>
    private List<VersionConfig>? _cachedVersions;
    private GameFolderInfo? _scannedFolder;
    private string? _scannedPath;
    private readonly Func<string, Task<VersionConfig>> _installLatest;
    private readonly Action<VersionConfig> _launch;

    /// <summary>刷新代号：并发触发多次刷新时，只有最新一次的结果允许上屏。</summary>
    private int _updateGeneration;

    private List<string> _gameTags;
    private bool _isLaunchingFeedback;
    private static I18nManager i18n => I18nManager.Instance;

    private DispatcherTimer? _tagTimer;
    private readonly Random _random = new();
    private string? _lastTag;

    internal MainPage(Func<string, Task<VersionConfig>> installLatest, Action<VersionConfig> launch)
    {
        _installLatest = installLatest;
        _launch = launch;
        InitializeComponent();
        SetNullInfo();
    }

    public MainPage() : this(TaskDownloadGameItem.InstallAndRefreshAsync, TaskLaunchGameItem.Launch)
    {
        UpdateLaunchLayout();

        #region 注册导航项

        RegisterTopItem(new TopBarItemInfo
        {
            ItemGlyph = "",
            ItemText = i18n["MainPage.Nav.Home"],
            Tag = "main:home",
            Page = typeof(MainHomePage)
        });
        RegisterTopItem(new TopBarItemInfo
        {
            ItemGlyph = "",
            ItemText = i18n["MainPage.Nav.Manager"],
            Tag = "main:manager",
            Page = typeof(MainManager)
        });
        RegisterTopItem(new TopBarItemInfo
        {
            ItemGlyph = "",
            ItemText = i18n["MainPage.Nav.Download"],
            Tag = "main:download",
            Page = typeof(DownloadRoot)
        });
#if WINDOWS
        RegisterTopItem(new TopBarItemInfo
        {
            ItemGlyph = "",
            ItemText = i18n["MainPage.Nav.Tools"],
            Tag = "main:toolsBox",
            Page = typeof(MainToolsBoxPage)
        });
#endif
        RegisterTopItem(new TopBarItemInfo
        {
            ItemGlyph = "\uF0B9",
            ItemText = i18n["MainPage.Nav.Multiplayer"],
            Tag = "main:multiplayer",
            Page = typeof(MainGravityConePage)
        });
        RegisterTopItem(new TopBarItemInfo
        {
            ItemGlyph = "",
            ItemText = i18n["MainPage.Nav.Setting"],
            Tag = "main:setting",
            Page = typeof(MainSettingPage)
        });

        #endregion

        Instance = this;

        IsEditMode = true;
        SelTag.SelectedIndex = 0;
        SelTag_OnSelectionChanged(null, null);

        RegisterService.API.RegisterNavigationBarItem = RegisterTopItem;

#if !ANNOUNCEMENT_PREVIEW
        if (GlobalModel.Config.Data.IsAutoCheckUpdate) Update();
#endif

        Loaded += async (sender, args) =>
        {
            try
            {
                PluginLoader.LoadAll();
            }
            catch
            {
            }

            try
            {
                PlatformCore.JumpList!.ConfigureJumpList();
            }
            catch (Exception exception)
            {
                Console.WriteLine($@"创建 JumpList 出现错误：{exception}");
            }

            _ = Models.Announcements.AnnouncementDialogs.ShowPendingAsync();
            StartTagTimer();
            await UpdateUIAsync();
        };

        DetachedFromVisualTree += (_, _) => StopTagTimer();

        (int Index, int Count, string? Path)? previousSelection = null;
        GlobalModel.Config.AfterSave += (sender, args) => Dispatcher.UIThread.Post(() =>
        {
            if (!IsLoaded) return;

            var config = GlobalModel.Config.Data;
            var selection = (config.GameFolderSelIndex, config.GameFolders.Count,
                config.GameFolders.ElementAtOrDefault(config.GameFolderSelIndex)?.GameFolderPath);
            if (previousSelection == selection) return;

            previousSelection = selection;
            _ = UpdateUIAsync();
        });
        Models.Global.GlobalModel.MainPageUpdateInstance = () =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Invoke(() => UpdateUIAsync());
        };
    }

    public bool IsEditMode { get; set; }

    #region 导航栏

    public Dictionary<string, TopBarItemInfo> TopBarItem { get; } = new();

    /// <summary>拿不到具体构建页时的兜底跳转：仓库的提交列表</summary>
    private const string CommitsPageUrl =
        "https://github.com/Round-Studio/BedrockBoot/commits/2.0-develop/";

    /// <summary>用系统默认浏览器打开链接；失败只记日志，不打断更新流程</summary>
    private static void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"打开浏览器失败（{url}）：{ex.Message}");
        }
    }

    /// <summary>能否直接下载 Commit 产物：已登录，且没有明确选择过「仅登录」</summary>
    private static bool CanDownloadCommitUpdate()
    {
        if (!GitHubTokenManager.IsLoggedIn) return false;

        // HasRepoScope 为 null 是旧版本保存的账户，权限未知，按有权限处理，避免无谓提示
        return GitHubTokenManager.ReadAccount()?.HasRepoScope != false;
    }

    internal static Grid BuildUpdateNotes(AnnouncementSummary? summary, string? fullNotes, Uri pageUrl)
    {
        var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), MaxHeight = 480, MaxWidth = 580 };
        var scroll = new ScrollViewer
        {
            Padding = new Thickness(10, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        panel.Children.Add(scroll);
        // DialogHost wraps all content in a ScrollViewer. Constrain this dialog to its
        // viewport so only the notes scroll, even when the window is shorter than 480.
        panel.AttachedToVisualTree += (_, _) =>
        {
            if (panel.FindAncestorOfType<ScrollViewer>() is { } outer &&
                outer.FindAncestorOfType<OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog.DialogContent>() != null)
                outer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        };

        var original = new StackPanel();
        StackPanel OriginalNotes()
        {
            if (original.Children.Count == 0)
            {
                var text = string.IsNullOrWhiteSpace(fullNotes) ? i18n["MainPage.Update.ChangelogUnavailable"] : fullNotes;
                try
                {
                    foreach (var control in HtmlToControlConverter.ConvertHtmlToControls(text, pageUrl))
                        original.Children.Add(control);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Update] {ex.Message}");
                    original.Children.Clear();
                    original.Children.Add(new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
                }
            }
            return original;
        }

        void ShowOriginal()
        {
            scroll.Content = OriginalNotes();
            scroll.Offset = default;
        }

        if (summary == null || summary.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            ShowOriginal();
            return panel;
        }

        var translated = new StackPanel { Spacing = 10 };
        AnnouncementDialogs.AddBody(translated, summary.Content);
        scroll.Content = translated;
        var toggle = new CheckBox
        {
            Content = i18n["MainPage.Update.ShowSummary"],
            IsChecked = true,
            Margin = new Thickness(10, 8, 10, 0)
        };
        AnnouncementExpiry.Watch(panel, summary.ExpiresAt, () =>
        {
            toggle.IsVisible = false;
            ShowOriginal();
        });
        if (string.IsNullOrWhiteSpace(fullNotes))
        {
            translated.Children.Add(new HyperlinkButton
            {
                Content = i18n["MainPage.Update.ViewAll"], NavigateUri = pageUrl
            });
            return panel;
        }

        Grid.SetRow(toggle, 1);
        panel.Children.Add(toggle);
        toggle.IsCheckedChanged += (_, _) =>
        {
            scroll.Content = toggle.IsChecked == true ? translated : OriginalNotes();
            scroll.Offset = default;
        };
        return panel;
    }

    public static async Task Update(bool isShowNeo = false)
    {
        try
        {
#if ANNOUNCEMENT_PREVIEW
            // The preview package can exercise the real notes view without offering an actual download.
            var previewNotes = Path.Combine(AppContext.BaseDirectory, "changelog.md");
            if (isShowNeo && File.Exists(previewNotes))
            {
                var tag = typeof(MainPage).Assembly.GetName().Version!.ToString();
                var preview = await AnnouncementService.GetUpdateSummaryAsync(tag, LanguageService.Current.Culture);
                var fullNotes = await File.ReadAllTextAsync(previewNotes);
                DialogHost.Show(new DialogInfo
                {
                    Title = string.Format(i18n["MainPage.Update.NewVersion"], tag),
                    Content = BuildUpdateNotes(preview, fullNotes, new Uri("https://github.com/Round-Studio/BedrockBoot/releases")),
                    CloseButtonText = i18n["Shared.Action.Confirm"]
                });
                return;
            }
#endif
            var result = await CheckUpdate.CheckAsync();
            if (result != null)
            {
                var body = result.Source == UpdateSource.Release
                    ? result.Release?.Body ?? result.FallbackBody
                    : result.WorkflowRun?.HeadCommit?.Message;

                // Commit 通道允许未登录查看更新内容，但下载产物必须登录并授予 repo 权限：
                // 未登录提示去登录，已登录但只有 user:email 则提示去补授权
                string? manualUrl = null;
                if (result.Source == UpdateSource.Action && !CanDownloadCommitUpdate())
                {
                    var githubLoggedIn = GitHubTokenManager.IsLoggedIn;
                    body = i18n[githubLoggedIn
                        ? "MainPage.Update.CommitNeedScopeHint"
                        : "MainPage.Update.CommitNeedLoginHint"] + "\n\n" + body;

                    // 拿不到本次构建页地址时退到提交列表页，总比让用户自己去翻
                    manualUrl = string.IsNullOrEmpty(result.WorkflowRun?.HtmlUrl)
                        ? CommitsPageUrl
                        : result.WorkflowRun.HtmlUrl;
                }

                var pageUrl = result.Release?.HtmlUrl ?? result.WorkflowRun?.HtmlUrl
                    ?? $"https://github.com/Round-Studio/BedrockBoot/blob/version/changelog/{Uri.EscapeDataString(result.DisplayName)}.md";
                var summary = result.Source == UpdateSource.Release
                    ? await AnnouncementService.GetUpdateSummaryAsync(result.DisplayName, LanguageService.Current.Culture)
                    : null;
                var panel = BuildUpdateNotes(summary, body, new Uri(pageUrl));

                DialogHost.Show(new DialogInfo
                {
                    Content = panel,
                    Title = string.Format(i18n["MainPage.Update.NewVersion"], result.DisplayName),
                    // 没有下载权限时不再给一个必然失败的"现在更新"，改为把人送到构建页手动下载
                    CloseButtonText = manualUrl == null
                        ? i18n["MainPage.Update.Action.Now"]
                        : i18n["MainPage.Update.Action.ManualDownload"],
                    PrimaryButtonText = i18n["Shared.Action.Cancel"],
                    CloseAction = () =>
                    {
                        if (manualUrl != null)
                        {
                            OpenInBrowser(manualUrl);
                            return;
                        }

                        TaskDownloadUpdateFileItem.Update(result);
                    }
                });
            }
            else if (isShowNeo)
            {
                DialogHost.Show(new DialogInfo
                {
                    Content = i18n["MainPage.Update.Action.Latest"],
                    Title = i18n["MainPage.Update.Title"],
                    CloseButtonText = i18n["Shared.Action.Confirm"]
                });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"更新失败：{ex}");

            // 查不到版本信息只说明 API 不可用，正式版还有 latest 直链、预览版还能从 version 分支
            // 读到版本号拼 Tag：给用户留一条「强制下载最新版」的退路，而不是只能干等 API 恢复
            var directUrl = await LauncherDirectDownloadHelper.ResolveUrlAsync(GlobalModel.Config.Data.UpdateType);
            if (directUrl == null)
            {
                await GitHubErrorDialog.ShowAsync(ex, i18n["GitHub.Error.CheckUpdate"], i18n["Shared.Action.Confirm"]);
                return;
            }

            await GitHubErrorDialog.ShowAsync(ex, i18n["GitHub.Error.CheckUpdate"], i18n["Shared.Action.Confirm"],
                i18n["MainPage.Update.DirectDownload"],
                () => TaskDownloadUpdateFileItem.ForceUpdate(directUrl));
        }
    }

    public void RegisterTopItem(TopBarItemInfo item)
    {
        IsEditMode = false;

        var tag = $"{item.Tag}:{Guid.NewGuid().ToString("N")}";

        TopBarItem.Add(tag, item);

        SelTag.Items.Add(new SelectBarItem
        {
            Tag = tag,
            Glyph = item.ItemGlyph
        });

        IsEditMode = true;
    }

    public void SelectTagPage(string tag)
    {
        var index = TopBarItem.ToList().FindIndex(x => x.Key.Contains(tag));
        SelTag.SelectedIndex = index;
    }

    private void SelTag_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEditMode)
            try
            {
                if (SelTag.SelectedItem == null) return;

                var item = (SelectBarItem)SelTag.SelectedItem;
                var tag = item.Tag as string;

                if (string.IsNullOrEmpty(tag) || !TopBarItem.ContainsKey(tag)) return;

                BedrockBootPage? page = null;

                if (TopBarItem[tag].Page is Type selPageType)
                    page = Activator.CreateInstance(selPageType) as BedrockBootPage;
                else
                    DialogHost.Show(new DialogInfo
                    {
                        Title = i18n["MainPage.Error.InvalidPage.Title"],
                        Content = string.Format(i18n["MainPage.Error.InvalidPage.Content"], tag),
                        CloseButtonText = i18n["Shared.Action.Confirm"]
                    });

                if (page == null) return;

                if (page.HeaderView != null) HeaderContent.NavigateTo(page.HeaderView);

                MainFrame.NavigateTo(page);
                if (tag.Contains("main:home"))
                {
                    VersionChooseCard.Margin = new(8);
                    BottomCard.Margin = new(8);
                    BottomBarCenter.IsVisible = true;
                    BottomBarFull.Opacity = 0;
                    GameLaunchBtn.Height = 58;
                    InstanceDesc.IsVisible = true;
                    GameLaunchBtn.Padding = new(14, 0, 8, 0);
                }
                else
                {
                    VersionChooseCard.Margin = new(0, 0, -1, -1);
                    BottomCard.Margin = new(0);
                    BottomBarCenter.IsVisible = false;
                    BottomBarFull.Opacity = 1;
                    GameLaunchBtn.Height = 41;
                    InstanceDesc.IsVisible = false;
                    GameLaunchBtn.Padding = new(8, 0);
                }

                UpdateLaunchLayout();
            }
            catch { }
    }

    #endregion

    private void StartTagTimer()
    {
        StopTagTimer();
        _tagTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _tagTimer.Tick += TagTimer_Tick;
        _tagTimer.Start();
    }

    private void StopTagTimer()
    {
        if (_tagTimer != null)
        {
            _tagTimer.Tick -= TagTimer_Tick;
            _tagTimer.Stop();
            _tagTimer = null;
        }
    }

    private void TagTimer_Tick(object? sender, EventArgs e)
    {
        if (_isLaunchingFeedback) return;
        if (_gameTags == null || _gameTags.Count == 0) return;
        if (!InstanceDesc.IsVisible) return;

        if (_gameTags.Count == 1)
        {
            InstanceDesc.Text = _gameTags[0];
            _lastTag = _gameTags[0];
            return;
        }

        string next;
        do
        {
            next = _gameTags[_random.Next(_gameTags.Count)];
        } while (next == _lastTag);

        _lastTag = next;
        InstanceDesc.Text = next;
    }

    private bool IsCurrentFolder(GameFolderInfo? folder) => folder != null &&
        ReferenceEquals(GlobalModel.Config.Data.GameFolders.ElementAtOrDefault(GlobalModel.Config.Data.GameFolderSelIndex), folder) &&
        _scannedPath == folder.GameFolderPath;

    private bool CanInstallLatest => _cachedVersions is { Count: 0 } && IsCurrentFolder(_scannedFolder);

    public void SetNullInfo(bool isNull = true)
    {
        var updating = _isUpdatingGameList;
        _isUpdatingGameList = true;
        try
        {
            if (isNull)
            {
                GameListChoose.Items.Clear();
                InstanceIconImage.Source = null;
                _gameTags = null;
            }
            GameListChoose.IsVisible = !isNull;
            LaunchInstanceContent.IsVisible = !isNull;
            EmptyLaunchLabel.IsVisible = isNull;
            GameLaunchBtn.IsEnabled = !_isLaunchingFeedback && (!isNull || CanInstallLatest);
            NullBox.IsVisible = isNull;
            EmptyInstallHint.IsVisible = isNull && CanInstallLatest;
            EmptyFolderHint.IsVisible = isNull && _scannedFolder == null;
            UnavailableFolderHint.IsVisible = isNull && _scannedFolder != null && !CanInstallLatest;
            GameInfoItem.IsVisible = !isNull;
            GameSettingBtn.IsVisible = !isNull;
        }
        finally { _isUpdatingGameList = updating; }
    }

    public void UpdateLaunchLayout()
    {
        if (GlobalModel.Config.Data.IsRightLaunchButton)
        {
            GameLaunchBtn.HorizontalAlignment = HorizontalAlignment.Right;
            VersionChooseCard.HorizontalAlignment = HorizontalAlignment.Left;
            VersionChooseCard.CornerRadius = new CornerRadius(0, 12, 0, 0);
            BackgroundBackBorder.CornerRadius = new CornerRadius(0, 12, 0, 0);
        }
        else
        {
            GameLaunchBtn.HorizontalAlignment = HorizontalAlignment.Left;
            VersionChooseCard.HorizontalAlignment = HorizontalAlignment.Right;
            VersionChooseCard.CornerRadius = new CornerRadius(12, 0, 0, 0);
            BackgroundBackBorder.CornerRadius = new CornerRadius(12, 0, 0, 0);
        }

        var isHomePage = SelTag.SelectedItem is SelectBarItem { Tag: string tag } && tag.Contains("main:home");
        BackgroundBorder.CornerRadius = isHomePage
            ? new CornerRadius(8)
            : GlobalModel.Config.Data.IsRightLaunchButton
                ? new CornerRadius(0, 8, 0, 0)
                : new CornerRadius(8, 0, 0, 0);
    }

    public async Task UpdateUIAsync()
    {
        // 并发守卫：AfterSave、MainPageUpdateInstance 可能同时触发两次刷新，
        // 后启动的先扫完、旧的后扫完，旧结果就会把新列表盖回去（删掉的实例"复活"）。
        // 每次刷新领取一个代号，扫描回来时只有代号仍然最新的那次允许上屏。
        var generation = ++_updateGeneration;

        try
        {
            IsEditMode = false;
            _isUpdatingGameList = true;

            if (GameListChoose == null)
            {
                Console.WriteLine(@"GameListChoose 控件未初始化");
                return;
            }

            var config = GlobalModel.Config.Data;
            var folders = config.GameFolders.ToArray();
            if (folders.Length == 0)
            {
                ApplyVersionList(generation, null, null);
                return;
            }

            var folderIndex = config.GameFolderSelIndex;
            var needsDefaultFolder = folderIndex < 0 || folderIndex >= folders.Length;
            if (needsDefaultFolder) folderIndex = 0;

            var requestedIndex = config.GameFolderSelIndex;
            var versions = await GameFolderHelper.ScanAsync(folders[folderIndex], verifyEmpty: true);
            if (generation != _updateGeneration || config.GameFolderSelIndex != requestedIndex) return;
            if (versions == null && !needsDefaultFolder)
            {
                if (!IsCurrentFolder(_scannedFolder) || _cachedVersions is not { Count: > 0 })
                    ApplyVersionList(generation, folders[folderIndex], null);
                return;
            }

            if (needsDefaultFolder && versions is not { Count: > 0 })
            {
                for (var index = 1; index < folders.Length && generation == _updateGeneration; index++)
                {
                    var candidateVersions = await GameFolderHelper.ScanAsync(folders[index], verifyEmpty: true);
                    if (candidateVersions is not { Count: > 0 }) continue;

                    folderIndex = index;
                    versions = candidateVersions;
                    break;
                }
            }

            if (generation != _updateGeneration || config.GameFolderSelIndex != requestedIndex ||
                !config.GameFolders.SequenceEqual(folders)) return;

            config.GameFolderSelIndex = folderIndex;
            ApplyVersionList(generation, folders[folderIndex], versions);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"UpdateUI执行出错: {ex}");
        }
        finally
        {
            if (generation == _updateGeneration)
            {
                _isUpdatingGameList = false;
                IsEditMode = true;
            }
        }
    }

    /// <summary>
    ///     把一代扫描结果应用到实例下拉。传 <c>null</c> 表示"没有可选实例"，此时才显示空态；
    ///     扫描失败（异常路径）不会走到这里，列表保持上一次的内容。
    ///     目录在扫描开始前就固定下来，避免等待期间目录切换把索引写错目录。
    /// </summary>
    private void ApplyVersionList(int generation, GameFolderInfo? gameFolder, List<VersionConfig>? versions)
    {
        if (generation != _updateGeneration) return; // 已被更新的刷新取代

        _scannedFolder = gameFolder;
        _scannedPath = gameFolder?.GameFolderPath;
        _cachedVersions = versions;
        if (gameFolder == null || versions is not { Count: > 0 })
        {
            SetNullInfo();
            return;
        }

        // GameSelIndex 在配置里跟着列表走：先按最新列表收敛边界，再选中，
        // 这样列表变短后不会选到越界索引，游戏目录共享给其它入口时索引也有效。
        if (gameFolder.GameSelIndex < 0 || gameFolder.GameSelIndex >= versions.Count) gameFolder.GameSelIndex = 0;

        GameListChoose.Items.Clear();
        versions.ForEach(v =>
        {
            GameListChoose.Items.Add(new ListBoxItem()
            {
                Margin = new Thickness(0,2),
                Content = new MainChooseGameItem(v)
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left
                },
                Padding = new Thickness(0),
            });
        });

        GameListChoose.SelectedIndex = gameFolder.GameSelIndex;

        UpdateGameInfo();
    }

    public async Task UpdateGameInfo()
    {
        try
        {
            if (GlobalModel.Config.Data.GameFolders.Count == 0 ||
                GlobalModel.Config.Data.GameFolderSelIndex < 0 ||
                GlobalModel.Config.Data.GameFolderSelIndex >= GlobalModel.Config.Data.GameFolders.Count)
            {
                SetNullInfo();
                return;
            }

            // 直接用最近一次扫描的缓存，不再全量重扫磁盘（那是同步 I/O，会把 UI 卡住）；
            // 列表由 UpdateUIAsync 刷新，这里只负责把选中实例的信息展示出来。
            var versions = _cachedVersions;
            if (versions is not { Count: > 0 })
            {
                SetNullInfo();
                return;
            }

            var gameFolder = GlobalModel.Config.Data.GameFolders[GlobalModel.Config.Data.GameFolderSelIndex];
            if (gameFolder.GameSelIndex < 0 || gameFolder.GameSelIndex >= versions.Count)
            {
                gameFolder.GameSelIndex = 0;
                GlobalModel.Config.Save();
            }

            var version = versions[gameFolder.GameSelIndex];

            GameInfoItem.Update(version);
            InstanceName.Text = version.Info.VersionName;
            _gameTags = version.GameTags;
            SetNullInfo(false);

            if (_gameTags != null && _gameTags.Count > 0)
            {
                string next;
                if (_gameTags.Count == 1)
                {
                    next = _gameTags[0];
                }
                else
                {
                    do
                    {
                        next = _gameTags[_random.Next(_gameTags.Count)];
                    } while (next == _lastTag);
                }
                _lastTag = next;
                InstanceDesc.Text = next;
            }

            var icon = await IconHelper.LoadGameIconAsync(ImageLoader.Shared, InstanceIconImage, IconHelper.GetGameIconUrl(version), 26);
            if (ReferenceEquals(ResolveSelectedVersion(), version)) InstanceIconImage.Source = icon;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"更新游戏信息失败：{ex.Message}");
            SetNullInfo();
        }
    }

    private void GameListChoose_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEditMode && !_isUpdatingGameList)
        {
            var selIndex = GameListChoose.SelectedIndex;

            if (selIndex >= 0 && GlobalModel.Config.Data.GameFolderSelIndex >= 0 &&
                GlobalModel.Config.Data.GameFolderSelIndex < GlobalModel.Config.Data.GameFolders.Count)
            {
                GlobalModel.Config.Data
                    .GameFolders[GlobalModel.Config.Data.GameFolderSelIndex].GameSelIndex = selIndex;
                GlobalModel.Config.Save();

                UpdateGameInfo();
            }
        }
    }

    private void GameSettingBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var version = ResolveSelectedVersion();
        if (version == null) return;

        Models.Global.GlobalModel.MainWindow.OpenDraw(new DrawInstanceContent(version),
            $"{version.Info.VersionName} - {version.Info.Version}", "\uE7FC");
    }

    private async void GameLaunchBtn_OnClick(object? sender, RoutedEventArgs e) => await LaunchSelectedAsync();

    internal async Task LaunchSelectedAsync()
    {
        if (_isLaunchingFeedback) return;
        var version = ResolveSelectedVersion();
        var folder = _scannedFolder;
        if (version == null && !CanInstallLatest) return;

        _isLaunchingFeedback = true;
        GameLaunchBtn.IsEnabled = false;
        try
        {
            if (version == null)
            {
                version = await InstallForLaunchAsync(folder!);
                if (version == null) return;
            }

            var previousDesc = InstanceDesc.Text;
            if (ReferenceEquals(ResolveSelectedVersion(), version)) InstanceDesc.Text = i18n["Task.Launch.Title"];
            try
            {
                _launch(version);
                await Task.Delay(2500);
            }
            finally
            {
                if (ReferenceEquals(ResolveSelectedVersion(), version)) InstanceDesc.Text = previousDesc;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            Models.Global.GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
            {
                Title = i18n["Task.Launch.Notice.Title"], Message = ex.Message, NoticeType = NoticeType.Error
            });
            await UpdateUIAsync();
        }
        finally
        {
            _isLaunchingFeedback = false;
            GameLaunchBtn.IsEnabled = ResolveSelectedVersion() != null || CanInstallLatest;
        }
    }

    private async Task<VersionConfig?> InstallForLaunchAsync(GameFolderInfo folder)
    {
        var path = folder.GameFolderPath;
        var installed = await _installLatest(path);
        bool StillRegistered() => folder.GameFolderPath == path && GlobalModel.Config.Data.GameFolders.Contains(folder);
        if (!StillRegistered()) return null;

        var games = await GameFolderHelper.ScanAsync(folder);
        if (!StillRegistered()) return null;
        var index = games?.FindIndex(game => CacheFiles.PathComparer.Equals(game.VersionPath, installed.VersionPath)) ?? -1;
        if (index < 0) throw new IOException(i18n["MainPage.Status.LoadFailed"]);

        folder.GameSelIndex = index;
        if (IsCurrentFolder(folder))
        {
            _isUpdatingGameList = true;
            try { ApplyVersionList(++_updateGeneration, folder, games); }
            finally { _isUpdatingGameList = false; IsEditMode = true; }
        }
        GlobalModel.Config.Save();
        MainManager.RefreshVersionListIfVisible();
        return games![index];
    }

    private void GameLaunchBtn_OnPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(GameLaunchBtn).Properties.IsRightButtonPressed) return;
        if (ResolveSelectedVersion() == null) return;
        if (Resources.TryGetResource("LaunchContextMenu", ActualThemeVariant, out var res) &&
            res is ContextMenu menu)
        {
            menu.Open(this);
            e.Handled = true;
        }
    }

    private void LaunchMenuLaunch_OnClick(object? sender, RoutedEventArgs e)
        => GameLaunchBtn_OnClick(sender, e);

    private void LaunchMenuSettings_OnClick(object? sender, RoutedEventArgs e)
        => GameSettingBtn_OnClick(sender, e);

    private void LaunchMenuOpenFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var version = ResolveSelectedVersion();
        if (version == null || string.IsNullOrWhiteSpace(version.VersionPath)) return;
        OpenDirectorySafe(version.VersionPath);
    }

    private void LaunchMenuOpenDataFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var version = ResolveSelectedVersion();
        if (version == null) return;
        var dataPath = BedrockBoot.Models.Pack.Game.Isolation.IsolationCore.GetRealPath(version);
        if (!string.IsNullOrWhiteSpace(dataPath)) OpenDirectorySafe(dataPath);
    }

    private static void OpenDirectorySafe(string path)
    {
        try
        {
            if (!System.IO.Directory.Exists(path)) return;
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"打开目录失败：{ex.Message}");
        }
    }

    /// <summary>
    ///     取当前选中的实例：直接从刷新时缓存的列表里拿，
    ///     不再每次点击都同步重扫磁盘（那会把 UI 线程卡到扫描结束）。
    /// </summary>
    private VersionConfig? ResolveSelectedVersion()
    {
        if (GlobalModel.Config.Data.GameFolders.Count == 0 ||
            GlobalModel.Config.Data.GameFolderSelIndex < 0 ||
            GlobalModel.Config.Data.GameFolderSelIndex >= GlobalModel.Config.Data.GameFolders.Count)
            return null;

        var gameFolder = GlobalModel.Config.Data.GameFolders[GlobalModel.Config.Data.GameFolderSelIndex];
        if (!IsCurrentFolder(_scannedFolder)) return null;
        var versions = _cachedVersions;

        if (versions is not { Count: > 0 } ||
            gameFolder.GameSelIndex < 0 || gameFolder.GameSelIndex >= versions.Count) return null;

        return versions[gameFolder.GameSelIndex];
    }
}