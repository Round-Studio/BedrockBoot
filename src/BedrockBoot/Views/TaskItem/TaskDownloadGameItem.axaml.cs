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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Service.Download;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Config;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.ShareData;
using BedrockBoot.Models.Pack.Game.Instance;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskDownloadGameItem : UserControl, ITaskItem
{
    private IDownload _downloader;
    private CancellationTokenSource _cancellationTokenSource;
    private string _taskStage = "";
    private double _taskProgress;
    private string _taskStatusText = "";
    private string _taskTitle = "";
    private bool _taskIsCompleted;
    private bool _taskIsIndeterminate;
    private double _shareProgress;
    private int _shareProgressPosted;

    /// <summary>
    ///     安装目录是否启用了资源共享。启用时安装完成后要多一步「合并共享资源」，
    ///    前面各阶段的总进度按比例压缩到 90%，给这一步留出 90%~100%
    /// </summary>
    private bool HasShareData { get; set; }

    private double StageProgress(double progress) => HasShareData ? progress * 0.9 : progress;

    public double Progress => _taskProgress;
    public string StatusText => _taskStatusText;
    public string Title => _taskTitle;
    public bool IsCompleted => _taskIsCompleted;
    public bool IsIndeterminate => _taskIsIndeterminate;

    public event Action<ITaskItem>? ProgressUpdated;

    protected void ReportProgress(double progress, string statusText, bool isIndeterminate = false)
    {
        progress = Math.Clamp(progress, 0, 100);
        _taskProgress = progress;
        _taskStatusText = statusText;
        _taskIsIndeterminate = isIndeterminate;

        if (Dispatcher.UIThread.CheckAccess())
        {
            MainProgressBar.IsIndeterminate = isIndeterminate;
            MainProgressBar.Value = progress;
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                MainProgressBar.IsIndeterminate = isIndeterminate;
                MainProgressBar.Value = progress;
            });
        }

        ProgressUpdated?.Invoke(this);
    }

    public TaskDownloadGameItem()
    {
        InitializeComponent();
    }

    public TaskDownloadGameItem(BuildInfo info, string url, bool? isUsePack, string dir, string gameName)
        : this(PlatformCore.CreateDownloader(info, isUsePack == true, dir, gameName), url) { }

    internal TaskDownloadGameItem(IDownload downloader, string url) : this() => Configure(downloader, url);

    private void Configure(IDownload downloader, string url)
    {
        _downloader = downloader;
        BuildInfo = downloader.BuildInfo;
        InstallFolder = downloader.InstallFolder;
        GameName = downloader.GameName;
        Url = url;
        IsUsePack = downloader.IsUsePack;
        _taskTitle = string.Format(I18nManager.Instance["Task.Game.Title.Format"], GameName, BuildInfo.ID);
        HasShareData = DetectShareData();
        InitializeDownloader();
    }

    public string InstallFolder { get; set; }
    public string GameName { get; set; }
    public string Url { get; set; }
    public bool IsUsePack { get; set; }
    public BuildInfo BuildInfo { get; set; }

    /// <summary>
    ///     本次安装是否真正成功。下载器的 Completed 回调只代表流程走到完成分支
    ///     （GDK 在解压完成时就触发），因此还要排除已经报过错的场景，
    ///     以及「回调已触发、但注册阶段被用户取消」的场景。
    ///     InstallAsync 内部会吞掉异常，调用方拿到正常返回并不代表安装成功。
    /// </summary>
    public bool IsInstallSucceeded => _installCompleted && !_installFailed && !_installCanceled;

    /// <summary>
    ///     本次安装是否被用户取消。取消后即使 Completed 已经触发过，也不能算成功：
    ///     GDK 的解压完成会先触发 Completed，随后的注册（Registered）阶段才是真正的终点。
    /// </summary>
    public bool IsInstallCanceled => _installCanceled;

    private bool _installCompleted;
    private bool _installFailed;
    private string? _installLeviLaminaVersion;
    private bool _installCanceled;

    private Exception? _installError;
    private VersionConfig? _installedInstance;

    private void InitializeDownloader()
    {
        _downloader.DownloadProgress = (text, progressInfo) =>
            Dispatcher.UIThread.Invoke(() => UpdateDownloadProgress(text, progressInfo));

        _downloader.MergeProgress = (text, percentage) =>
            Dispatcher.UIThread.Invoke(() => UpdateMergeProgress(text, percentage));

        _downloader.ExtractionProgress = (text, percentage) =>
            Dispatcher.UIThread.Invoke(() => UpdateExtractionProgress(text, percentage));

        _downloader.DeploymentProgress = (text, progress) =>
            Dispatcher.UIThread.Invoke(() => UpdateDeploymentProgress(text, progress));

        _downloader.StatusText = text =>
            Dispatcher.UIThread.Invoke(() => MainText.Text = text);

        _downloader.InstallStateChanged = states =>
            Dispatcher.UIThread.Invoke(() => HandleInstallState(states));

        _downloader.ErrorOccurred = (title, message, ex) =>
            Dispatcher.UIThread.Invoke(() =>
            {
                if (_installFailed || _cancellationTokenSource?.IsCancellationRequested == true) return;
                _installFailed = true;
                _installError = ex ?? new IOException(message);
                if (!_downloader.RequireNewInstance) ShowErrorDialog(title, message, ex);
            });

        _downloader.Completed = c =>
            Dispatcher.UIThread.Invoke(() =>
            {
                // Completed 在 GDK（Extracted）与非 GDK（Registered）分支都可能触发，
                // 且 InstallAsync 结束前还会再触发一次，这里只做标记，重复触发无副作用
                _installCompleted = true;

                // 取消之后才到的完成回调（GDK 解压完成即 Completed，注册阶段才被取消）
                // 不能把界面刷成"已完成"——真正结束与否由 IsInstallSucceeded 判定
                if (_installCanceled) return;

                MainSpeedText.Text = I18nManager.Instance["Task.Game.Status.Completed"];
                ReportProgress(StageProgress(100), I18nManager.Instance["Task.Game.Status.Completed"]);
            });
    }

    /// <summary>
    ///     读取安装目录的资源共享开关。不落盘，避免在没启用过的目录里凭空写出一份配置
    /// </summary>
    private bool DetectShareData()
    {
        try
        {
            var configFile = Path.Combine(GameInfoHelper.ResolveGamePath(InstallFolder),
                "config", "BedrockBoot2", "config.json");
            return new ConfigEntity<GameFolderConfig>(configFile, false).Data.IsEnableShareData;
        }
        catch (Exception e)
        {
            Console.WriteLine($@"[ShareData] Failed to read share data config: {e.Message}");
            return false;
        }
    }

    /// <summary>
    ///     安装成功后检测所在目录是否启用资源共享，启用了则构建引索并把资源文件合并进公共对象库。
    ///     合并失败不影响「游戏已安装」的结论，只提示错误
    /// </summary>
    private void MigrateShareData()
    {
        var gameRoot = GameInfoHelper.ResolveGamePath(InstallFolder);

        try
        {
            HasShareData = DetectShareData();
            if (!HasShareData) return;

            var instance = !_downloader.RequireNewInstance
                ? GameInfoHelper.GetVersionConfig(Path.Combine(GameInfoHelper.GetVersionsPath(InstallFolder), GameName))
                : _installedInstance;
            if (instance == null || instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return;

            Dispatcher.UIThread.Invoke(() =>
            {
                InsShareDataPanel.IsVisible = true;
                InsShareDataBar.Value = 0;
            });

            using var lease = SharedAssetStorage.BeginChange(gameRoot);
            new ShareCore(gameRoot).MigrateInstanceToShareData(instance, UpdateShareProgress);
            UpdateShareProgress(1);
        }
        catch (Exception e)
        {
            Console.WriteLine($@"[ShareData] Failed to merge share data: {e}");
            Dispatcher.UIThread.Invoke(() => ShowNotice(
                string.Format(I18nManager.Instance["Task.Game.ShareData.Failed"], e.Message), NoticeType.Error));
        }
    }

    /// <summary>
    ///     合并共享资源的进度（0~1），由工作线程逐文件触发；用待处理标志合流，UI 线程最多排一个刷新
    /// </summary>
    private void UpdateShareProgress(double progress)
    {
        Volatile.Write(ref _shareProgress, progress);
        if (Interlocked.CompareExchange(ref _shareProgressPosted, 1, 0) == 1) return;

        Dispatcher.UIThread.Post(() =>
        {
            // 先清标志再取值：之后的回调会再排一次刷新，这次取到的一定是清标志前的最新值
            Interlocked.Exchange(ref _shareProgressPosted, 0);
            var value = Volatile.Read(ref _shareProgress);

            InsShareDataBar.Value = value * 100;

            var text = $"{I18nManager.Instance["Task.Game.Step.ShareData"]} {value * 100:F0}%";
            MainText.Text = text;
            MainSpeedText.Text = "";
            ReportProgress(StageProgress(100) + value * (100 - StageProgress(100)), text);
        });
    }

    private void UpdateMergeProgress(string text, double percentage)
    {
        InsMergeBar.IsIndeterminate = false;
        InsMergeBar.Value = percentage;
        MainText.Text = text;
        ReportProgress(StageProgress(35 + percentage * 0.15), text);
    }

    internal static async Task<VersionConfig> InstallForPackAsync(BuildInfo info, string url, bool useCache, string folder,
        string name, IProgress<IntegrationProgress> progress, CancellationToken token, Action changeSource)
    {
        return await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            var item = new TaskDownloadGameItem(info, url, useCache, folder, name);
            return await item.RunForPackAsync(progress, token, changeSource);
        });
    }

    internal Task<VersionConfig> RunForPackAsync(IProgress<IntegrationProgress> progress,
        CancellationToken token, Action? changeSource = null) => RunNewInstanceAsync(token, progress, changeSource);

    // Register the regular install card before querying the version list. The same cancellation
    // source covers version discovery, cache validation, source probing and installation.
    internal static async Task<VersionConfig> InstallAndRefreshAsync(string folder)
    {
        var item = new TaskDownloadGameItem();
        var installed = await item.InstallLatestAsync(folder);
        _ = BedrockBoot.Models.Helper.StorageRefresh.InstalledAsync(folder, item.GameName,
            item.HasShareData && item.BuildInfo.BuildType != MinecraftBuildTypeVersion.UWP);
        return installed;
    }

    internal Task<VersionConfig> InstallLatestAsync(string folder,
        Func<CancellationToken, Task<BuildInfo>>? fetch = null,
        Func<BuildInfo, string, string, IDownload>? create = null)
    {
        InstallFolder = folder;
        CardTitle.Text = _taskTitle = I18nManager.Instance["Task.Game.Title"];
        MainText.Text = I18nManager.Instance["QuickInstall.CheckVersion"];
        InsGetUrlBar.IsIndeterminate = true;
        ReportProgress(0, MainText.Text, true);
        return RunNewInstanceAsync(CancellationToken.None, prepare: async token =>
        {
            var build = await (fetch ?? QuickGameInstall.FetchReleaseAsync)(token);
            token.ThrowIfCancellationRequested();
            var name = await Task.Run(() => QuickGameInstall.PrepareTarget(folder, build), token);
            token.ThrowIfCancellationRequested();
            var downloader = create?.Invoke(build, folder, name) ?? PlatformCore.CreateDownloader(build, true, folder, name);
            Configure(downloader, string.Empty);
            downloader.ResolveDownloadUrlAsync = async ct =>
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    MainText.Text = I18nManager.Instance["QuickInstall.TestSources"];
                    ReportProgress(0, MainText.Text, true);
                });
                return await QuickGameInstall.SelectSourceAsync(build, ct);
            };
            MainText.Text = I18nManager.Instance["Task.Game.Step.GetUrl"];
        });
    }

    private async Task<VersionConfig> RunNewInstanceAsync(CancellationToken parent,
        IProgress<IntegrationProgress>? progress = null, Action? changeSource = null,
        Func<CancellationToken, Task>? prepare = null)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(parent);
        _cancellationTokenSource = cancellation;
        var token = cancellation.Token;
        var manager = GlobalModel.TaskManager;
        var id = manager.AddTask(this);
        var succeeded = false;
        void Report(ITaskItem item) => progress?.Report(new(Math.Min(99, item.Progress), item.StatusText));
        if (progress != null) ProgressUpdated += Report;
        try
        {
            if (prepare != null) await prepare(token);
            token.ThrowIfCancellationRequested();
            _downloader.RequireNewInstance = true;
            await RunInstallAsync(token);
            token.ThrowIfCancellationRequested();
            if (IsInstallCanceled) throw new OperationCanceledException(_cancellationTokenSource.Token);
            if (!IsInstallSucceeded || _installedInstance == null)
            {
                var error = _installError ?? new IOException(I18nManager.Instance["Task.IntegrationPack.Error.NoVersion"]);
#if WINDOWS
                if (BedrockBoot.Windows.Models.Game.UwpPackageConflict.IsMatch(error)) throw error;
#endif
                if (changeSource != null)
                    DialogHost.Show(CreateDownloadErrorDialog(Title, error.Message, changeSource));
                throw error;
            }
            succeeded = true;
            return _installedInstance;
        }
        finally
        {
            _taskIsCompleted = true;
            if (token.IsCancellationRequested) _installCanceled = true;
            if (progress != null) ProgressUpdated -= Report;
            manager.RemoveTask(id, succeeded);
        }
    }

    public void Install(Action installed) => _ = InstallAndNotifyAsync(installed);

    private async Task InstallAndNotifyAsync(Action installed)
    {
        _cancellationTokenSource = new CancellationTokenSource();
        await RunInstallAsync(_cancellationTokenSource.Token);
        _taskIsCompleted = true;
        installed?.Invoke();
    }

    private Task RunInstallAsync(CancellationToken token)
    {
        CardTitle.Text = _taskTitle;

        InsGetUrlBar.IsIndeterminate = true;
        if (BuildInfo.BuildType == MinecraftBuildTypeVersion.GDK)
            InsInstallGamePanel.IsVisible = false;

        return Task.Run(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                await _downloader.InstallAsync(Url, token);
                // Completed 可能早于注册结束或重复触发，不能在回调里接力安装整合包。
                token.ThrowIfCancellationRequested();
                if (!IsInstallSucceeded) return;
                if (_downloader.RequireNewInstance)
                {
                    var path = Path.Combine(GameInfoHelper.GetVersionsPath(InstallFolder), GameName);
                    _installedInstance = GameInfoHelper.GetVersionConfig(path)
                        ?? throw new IOException(I18nManager.Instance["Task.IntegrationPack.Error.NoVersion"]);
                }
                MigrateShareData();
                if (!_downloader.RequireNewInstance)
                    _ = BedrockBoot.Models.Helper.StorageRefresh.InstalledAsync(InstallFolder, GameName,
                        HasShareData && BuildInfo.BuildType != MinecraftBuildTypeVersion.UWP);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                _installCanceled = true;
            }
            catch (Exception ex)
            {
                _installFailed = true;
                _installError = ex;
                if (!_downloader.RequireNewInstance)
                    Dispatcher.UIThread.Post(() => ShowErrorDialog(Title, ex.Message, null));
            }
            finally
            {
                if (token.IsCancellationRequested) _installCanceled = true;
            }
        });
    }

    private void UpdateDownloadProgress(string text, DownloadProgressInfo progressInfo)
    {
        if (InsGetUrlBar.IsIndeterminate)
        {
            InsGetUrlBar.IsIndeterminate = false;
            InsGetUrlBar.Value = 100;
        }

        InsDownGameBar.Update(progressInfo.Percentage, progressInfo.TotalBytes, progressInfo.Segments);
        MainText.Text = text;
        ReportProgress(StageProgress(progressInfo.Percentage * 0.35), text);

        if (!string.IsNullOrEmpty(progressInfo.Speed))
            MainSpeedText.Text = string.Format(I18nManager.Instance["Common.Unit.Speed"], progressInfo.Speed);
    }

    private void UpdateExtractionProgress(string text, double percentage)
    {
        InsUnZipBar.IsIndeterminate = false;
        InsUnZipBar.Value = percentage;
        MainText.Text = text;
        ReportProgress(StageProgress(50 + percentage * 0.25), text);
    }

    private void UpdateDeploymentProgress(string text, DeploymentProgressInfo progress)
    {
        InsInstallGameBar.Value = progress.Percentage;
        MainText.Text = text;
        ReportProgress(StageProgress(75 + progress.Percentage * 0.25), text);
    }

    private void HandleInstallState(InstallStates states)
    {
        switch (states)
        {
            case InstallStates.Extracting:
                InsUnZipBar.IsIndeterminate = false;
                break;

            case InstallStates.Extracted:
                InsUnZipBar.Value = 100;
                MainSpeedText.Text = I18nManager.Instance["Task.Game.Status.LocalInstalling"];
                ReportProgress(StageProgress(75), I18nManager.Instance["Task.Game.Status.LocalInstalling"]);
                break;

#if WINDOWS
            case InstallStates.Cleared:
                InsInstallGameBar.IsIndeterminate = true;
                break;

            case InstallStates.Registering:
                InsInstallGameBar.IsIndeterminate = false;
                break;

            case InstallStates.Registered:
                InsInstallGameBar.Value = 100;
                ReportProgress(StageProgress(100), I18nManager.Instance["Task.Game.Status.Completed"]);
                break;
#endif
        }
    }

    private void ShowErrorDialog(string title, string message, Exception? ex)
    {
#if WINDOWS
        if (BuildInfo.BuildType == MinecraftBuildTypeVersion.UWP &&
            BedrockBoot.Windows.Models.Game.UwpPackageConflict.IsMatch(ex))
        {
            Console.WriteLine($"UWP 安装失败 ({GameName}): {ex}");
            Helper.UwpUninstallDialog.ShowInstallConflict(GameName);
            return;
        }
#endif
        if (ex != null)
            message += $"\n\n{string.Format(I18nManager.Instance["Task.Game.Error.Detail"], ex.Message)}";

        DialogHost.Show(CreateDownloadErrorDialog(title, message, () =>
            new InstanceInstaller(BuildInfo).Install(_installLeviLaminaVersion, GameName, InstallFolder)));
    }

    internal static DialogInfo CreateDownloadErrorDialog(string title, string message, Action changeSource) => new()
    {
        Title = title,
        Content = message,
        // OnePointUI 最右侧的按钮使用 CloseButton 槽位。
        CloseButtonText = I18nManager.Instance["Task.Game.Error.ChangeSource"],
        CloseAction = changeSource,
        AccountButton = DialogButtons.CloseButton,
        SecondaryButtonText = I18nManager.Instance["MainWindow.Common.Confirm"]
    };

    public static void Install(
        BuildInfo info,
        string url,
        bool? isUsePack,
        string dir,
        string gameName,
        Action? installedCallBack = null,
        string? installLeviLaminaVersion = null)
    {
        // 下载开始提示：任务入队后立刻给一次反馈
        ShowNotice(
            string.Format(I18nManager.Instance["Task.Game.Notice.Added"], gameName),
            NoticeType.Info);

        var body = new TaskDownloadGameItem(info, url, isUsePack, dir, gameName)
        {
            _installLeviLaminaVersion = installLeviLaminaVersion
        };
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.Install(() => Dispatcher.UIThread.Post(() =>
        {
            GlobalModel.TaskManager.RemoveTask(tuid, body.IsInstallSucceeded);

            if (body.IsInstallSucceeded)
            {
                // 安装完成提示
                ShowNotice(
                    string.Format(I18nManager.Instance["Task.Game.Notice.Success"], gameName),
                    NoticeType.Success);

                // 新版本落盘后立即刷新版本列表，避免要切页才看得到
                RefreshVersionLists();

                // 游戏本体就绪后接力安装 LeviLamina（选了加载器且拿到了有效版本号才走）
                if (!string.IsNullOrEmpty(installLeviLaminaVersion))
                    InstallLeviLaminaAfterGame(body, installLeviLaminaVersion);
            }
            else if (body.IsInstallCanceled)
            {
                // 用户取消：既不是成功也不是失败，别再刷"安装成功"，也不刷新列表
                ShowNotice(
                    string.Format(I18nManager.Instance["Task.Game.Notice.Cancelled"], gameName),
                    NoticeType.Info);
            }

            installedCallBack?.Invoke();
        }));
    }

    /// <summary>
    ///     游戏安装成功后按所选版本安装 LeviLamina：走任务列表安装项（TaskInstallLeviLaminaItem）。
    ///     安装目标路径与下载器落盘布局一致：游戏根目录/bedrock_versions|versions/实例名。
    /// </summary>
    private static void InstallLeviLaminaAfterGame(TaskDownloadGameItem body, string version)
    {
        try
        {
            var versionPath = Path.Combine(
                GameInfoHelper.GetVersionsPath(body.InstallFolder),
                body.GameName);

            var instance = GameInfoHelper.GetVersionConfig(versionPath);
            if (instance == null)
            {
                ShowNotice("游戏实例未就绪，已跳过 LeviLamina 安装", NoticeType.Error);
                return;
            }

            TaskInstallLeviLaminaItem.Install(instance, version);
        }
        catch (Exception ex)
        {
            ShowNotice($"LeviLamina 安装启动失败：{ex.Message}", NoticeType.Error);
        }
    }

    private static void ShowNotice(string message, NoticeType type)
    {
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Game.Notice.Title"],
            Message = message,
            NoticeType = type
        });
    }

    private static void RefreshVersionLists()
    {
        // 实例管理页正在显示时由它自己重建列表（其 UpdateGameList 内部会顺带刷新主页版本下拉）；
        // 页面未显示则刷新主页版本下拉。逻辑集中在 MainManager，删除实例等场景共用。
        MainManager.RefreshVersionLists();
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        // 取消是"请求"不是"结果"：真正停下来要等 InstallAsync 抛令牌，可能还有一小段延迟，
        // 所以点下去先立刻给个反馈，并把按钮禁掉避免重复点
        if (_cancellationTokenSource == null || _cancellationTokenSource.IsCancellationRequested) return;

        if (sender is Button button) button.IsEnabled = false;

        TryCancel();
    }

    /// <summary>请求取消安装，UI 反馈由进度文本自行刷新（退出场景没有 UI 可刷）</summary>
    public bool TryCancel()
    {
        if (_taskIsCompleted || _cancellationTokenSource == null || _cancellationTokenSource.IsCancellationRequested) return false;

        var cancelling = I18nManager.Instance["Task.Game.Status.Cancelling"];
        MainText.Text = cancelling;
        ReportProgress(_taskProgress, cancelling, _taskIsIndeterminate);

        _cancellationTokenSource.Cancel();
        return true;
    }
}