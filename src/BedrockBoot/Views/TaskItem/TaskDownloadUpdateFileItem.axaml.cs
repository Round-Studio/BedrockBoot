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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models;
using BedrockBoot.Models.Account.Github;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using Octokit;
using OnePointUI.Avalonia.Base.Entry;
using Round.SDK.Entity;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;
using Path = System.IO.Path;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskDownloadUpdateFileItem : UserControl, ITaskItem
{
    private static readonly SemaphoreSlim UpdateGate = new(1, 1);
    private readonly string _currentExecutablePath = GetCurrentLauncherPath();
    private bool _handoffStarted;
    private readonly object _handoffLock = new();
    private readonly string? _directUrl;

    private Action _cancelCallBack = () => { };
    private CancellationTokenSource? _cts;
    private double _taskProgress;
    private string _taskStatusText = "";
    private string _taskTitle = "";
    private bool _taskIsCompleted;
    private bool _taskIsIndeterminate = true;

    public double Progress => _taskProgress;
    public string StatusText => _taskStatusText;
    public string Title => _taskTitle;
    public bool IsCompleted => _taskIsCompleted;
    public bool IsIndeterminate => _taskIsIndeterminate;

    public event Action<ITaskItem>? ProgressUpdated;

    protected void ReportProgress(double progress, string statusText, bool isIndeterminate = false)
    {
        _taskProgress = progress;
        _taskStatusText = statusText;
        _taskIsIndeterminate = isIndeterminate;
        // Download completion is not installation completion; bundle preparation can still fail.
        ProgressUpdated?.Invoke(this);
    }

    public TaskDownloadUpdateFileItem()
    {
        InitializeComponent();
    }

    public TaskDownloadUpdateFileItem(UpdateCheckResult result) : this()
    {
        Result = result;
        _taskTitle = string.Format(I18nManager.Instance["Task.Update.Title.Format"], result.DisplayName);
    }

    /// <summary>
    ///     强制下载构造：API 不可用时按直链拉取，没有 <see cref="UpdateCheckResult" />。
    /// </summary>
    public TaskDownloadUpdateFileItem(string directUrl, string displayName) : this()
    {
        _directUrl = directUrl;
        _taskTitle = string.Format(I18nManager.Instance["Task.Update.Title.Format"], displayName);
    }

    public UpdateCheckResult Result { get; set; } = null!;

    public void Update(Action cancelCallBack)
    {
        _cancelCallBack = cancelCallBack;
        CardTitle.Text = _taskTitle;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        Task.Run(async () =>
        {
            var entered = false;
            try
            {
                entered = await UpdateGate.WaitAsync(0, token);
                if (!entered)
                    throw new InvalidOperationException(I18nManager.Instance["Task.Update.Busy"]);
                string downloadUrl;
                string assetName;
                long? expectedSize = null;
                string? userToken = null;

                // 直链来源有二：强制下载构造传入的地址，或 API 不可用时由 version 分支版本号拼出的地址。
                // 两者都没有 Release 对象，所有按 Source 分支的逻辑都必须先排除它们
                var directUrl = _directUrl ?? Result?.DirectDownloadUrl;
                var isAction = directUrl == null && Result is { Source: UpdateSource.Action };

                if (directUrl != null)
                {
                    downloadUrl = directUrl;
                    assetName = Path.GetFileName(new Uri(directUrl).AbsolutePath);
                }
                else if (Result?.Source == UpdateSource.Release)
                {
                    var asset = SelectPreferredAsset();
                    if (asset == null)
                        throw new InvalidOperationException(I18nManager.Instance["Task.Update.Error.NoAsset"]);

                    downloadUrl = asset.BrowserDownloadUrl;
                    assetName = asset.Name;
                    if (asset.Size > 0) expectedSize = asset.Size;
                }
                else
                {
                    // Action 产物必须登录才能读，令牌过期时先续期（401 由 ExecuteAsync 兜底重试）
                    try
                    {
                        userToken = await GitHubTokenManager.GetValidTokenAsync();
                    }
                    catch (GitHubReauthRequiredException)
                    {
                        userToken = null;
                    }

                    if (string.IsNullOrEmpty(userToken))
                        throw new InvalidOperationException(I18nManager.Instance["Task.Update.Error.GithubNotLoggedIn"]);

                    var artifact = await SelectPreferredArtifactAsync();
                    if (artifact == null)
                        throw new InvalidOperationException(I18nManager.Instance["Task.Update.Error.NoActionAsset"]);

                    downloadUrl = artifact.ArchiveDownloadUrl;
                    assetName = $"{artifact.Name}.zip";
                }

                var attemptPath = Path.Combine(PathsList.UpdatePath, "download-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(attemptPath);
                if (Path.GetFileName(assetName) != assetName || string.IsNullOrWhiteSpace(assetName))
                    throw new InvalidOperationException(I18nManager.Instance["Task.Update.Error.BadPayload"]);
                var downloadPath = Path.Combine(attemptPath, assetName);

                var progressHandler = new Progress<DownloadProgress>(progress =>
                {
                    var status = string.IsNullOrEmpty(progress.Message)
                        ? $"{progress.ProgressPercentage:F2} %" : progress.Message;
                    ReportProgress(progress.ProgressPercentage, status);
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        ProgressBar.Update(progress);
                        ProgressText.Text = status;
                    });
                });

                // Action 产物位于 api.github.com，必须带令牌换签名地址；签名地址只认签名，
                // 下载时不能再带 Authorization（带了会被 Azure 判成认证失败，回 403）
                if (isAction)
                {
                    var signedUrl = await GitHubApiClient.ResolveArtifactDownloadUrlAsync(downloadUrl, token);

                    using var downloader =
                        new MultiThreadDownloader(GlobalModel.Config.Data.DownloadChunkCount, 256 * 1024);

                    await downloader.DownloadAsync(signedUrl, downloadPath, progressHandler, token);
                }
                else
                {
                    var download = new GithubFilesDownloader(
                        GlobalModel.Config.Data.DownloadChunkCount,
                        256 * 1024)
                    {
                        MinimumFileSize = 1024 * 1024,
                        ExpectedFileSize = expectedSize
                    };

                    await download.DownloadAsync(downloadUrl, downloadPath, progressHandler, token);
                }

                await Task.Delay(100, token);

                if (string.IsNullOrWhiteSpace(_currentExecutablePath) || !File.Exists(_currentExecutablePath))
                    throw new FileNotFoundException(I18nManager.Instance["Task.Update.Error.NoExecutable"], _currentExecutablePath);

                if (isAction)
                {
                    var extractDir = Path.Combine(attemptPath, "extracted");
                    Directory.CreateDirectory(extractDir);
                    System.IO.Compression.ZipFile.ExtractToDirectory(downloadPath, extractDir);
                    var payloads = Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories)
                        .Where(f => LauncherUpdatePackage.MatchesAsset(Path.GetFileName(f),
                            LauncherUpdatePackage.CurrentPlatform,
                            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture)).ToArray();
                    if (payloads.Length != 1)
                        throw new FileNotFoundException(I18nManager.Instance["Task.Update.Error.NoExtractedExe"], extractDir);
                    downloadPath = payloads[0];
                }

                if (!OperatingSystem.IsMacOS())
                    AppUpdater.EnsureExecutableForCurrentPlatform(downloadPath);
                ShowPhase("Task.Update.Preparing");

                // PreLoad.NET 是启动器依赖的组件：更新启动器前必须把它补到最新（没有开关可关），
                // 组件没更新成功就中止本次更新，避免新版本启动器跑在旧组件上
                if (!await PreLoadDependencyHelper.CheckBeforeLauncherUpdateAsync())
                {
                    PreLoadDependencyHelper.ShowBlockedDialog();
                    throw new InvalidOperationException(I18nManager.Instance["Task.PreLoad.BeforeUpdate.Blocked"]);
                }

                token.ThrowIfCancellationRequested();
                if (OperatingSystem.IsMacOS())
                {
                    await AppUpdater.PrepareMacOSUpdateAsync(_currentExecutablePath, downloadPath, token,
                        CommitHandoff);
                    // The replacement binary records its own SHA after successful startup.
                    Environment.Exit(0);
                    return;
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = _currentExecutablePath,
                    UseShellExecute = false
                };
                startInfo.ArgumentList.Add("-updatev2");
                startInfo.ArgumentList.Add(downloadPath);

                CommitHandoff();
                using var updater = Process.Start(startInfo)
                    ?? throw new IOException("Could not start the update helper.");

                // 记录已应用的提交 SHA。正常运行时检查以运行中二进制自带的 SHA 为准
                // （InformationalVersion 的 '+' 后缀），这条记录只是二进制缺少 SHA 后缀时的兜底。
                // 必须放在 PreLoad 检查通过、更新程序进程成功启动之后——提前记录的话，
                // 后续任一步失败都会让这个提交在下次检查时被当成"已应用"而从界面消失
                if (isAction && !string.IsNullOrEmpty(Result?.WorkflowRun?.HeadSha))
                    CheckUpdate.RecordAppliedCommitSha(Result.WorkflowRun.HeadSha);

                await Task.Delay(100);
                Environment.Exit(0);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Console.WriteLine(@"更新任务已取消");
                await Dispatcher.UIThread.InvokeAsync(() => _cancelCallBack());
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"更新任务失败: {ex}");
                var key = ex is MacOSUpdateException mac ? mac.ResourceKey : "Task.Update.Failed";
                ShowFailure(I18nManager.Instance[key], ex.Message);
            }
            finally
            {
                if (entered) UpdateGate.Release();
            }
        });
    }

    /// <summary>
    ///     把任务切到失败状态：停掉不确定进度的动画、进度条隐藏、错误文案直接写在卡片上。
    ///     只改属性不碰控件的话界面不会有任何变化（<see cref="ProgressUpdated" /> 只用来算总进度）。
    /// </summary>
    private void ShowPhase(string key)
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var text = I18nManager.Instance[key];
            ReportProgress(99, text, true);
            ProgressText.Text = text;
            ProgressBar.IsIndeterminate = true;
        });
    }

    private void ShowFailure(string message, string? details = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowFailure(message, details));
            return;
        }

        _taskProgress = 100;
        _taskStatusText = message;
        _taskIsCompleted = true;
        _taskIsIndeterminate = false;

        ProgressBar.IsIndeterminate = false;
        ProgressBar.IsVisible = false;
        ProgressText.Text = message;
        ToolTip.SetTip(ProgressText, details ?? message);
        if (!ProgressText.Classes.Contains("critical"))
            ProgressText.Classes.Add("critical");

        ProgressUpdated?.Invoke(this);

        Models.Global.GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Update.Notice.Title"],
            Message = message,
            NoticeType = NoticeType.Error
        });
    }

    public static void Update(UpdateCheckResult result)
    {
        Models.Global.GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Update.Notice.Title"],
            Message = I18nManager.Instance["Task.Update.Notice.Message"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskDownloadUpdateFileItem(result);
        var taskId = Models.Global.GlobalModel.TaskManager.AddTask(body);

        body.Update(() => Models.Global.GlobalModel.TaskManager.RemoveTask(taskId));
    }

    /// <summary>
    ///     强制下载最新版：查不到版本信息时按直链直接下载并走同一套替换重启流程。
    /// </summary>
    public static void ForceUpdate(string directUrl)
    {
        Models.Global.GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Update.Notice.Title"],
            Message = I18nManager.Instance["Task.Update.Notice.Message"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskDownloadUpdateFileItem(directUrl,
            I18nManager.Instance["MainPage.Update.DirectDisplayName"]);
        var taskId = Models.Global.GlobalModel.TaskManager.AddTask(body);

        body.Update(() => Models.Global.GlobalModel.TaskManager.RemoveTask(taskId));
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    public bool TryCancel()
    {
        if (_taskIsCompleted)
        {
            _cancelCallBack();
            return true;
        }
        lock (_handoffLock)
        {
            if (_handoffStarted || _cts == null || _cts.IsCancellationRequested) return false;
            _cts.Cancel();
            return true;
        }
    }

    private void CommitHandoff()
    {
        lock (_handoffLock)
        {
            _cts!.Token.ThrowIfCancellationRequested();
            _handoffStarted = true;
        }
    }

    private ReleaseAsset? SelectPreferredAsset() => Result.Release?.Assets.FirstOrDefault(asset =>
        LauncherUpdatePackage.MatchesAsset(asset.Name, LauncherUpdatePackage.CurrentPlatform,
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture));

    private async Task<Artifact?> SelectPreferredArtifactAsync()
    {
        var run = Result.WorkflowRun;
        if (run == null)
            return null;

        var artifacts = await GitHubApiClient.ExecuteAsync(
            github => github.Actions.Artifacts.ListWorkflowArtifacts("Round-Studio", "BedrockBoot", run.Id));

        return artifacts.Artifacts.FirstOrDefault(a => LauncherUpdatePackage.MatchesArtifact(a.Name,
            a.Expired, LauncherUpdatePackage.CurrentPlatform,
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture));
    }

    private static string GetCurrentLauncherPath()
    {
        if (OperatingSystem.IsLinux())
        {
            var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
            if (!string.IsNullOrWhiteSpace(appImagePath))
                return appImagePath;
        }

        return Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
    }
}