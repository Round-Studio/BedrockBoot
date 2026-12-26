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
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Core.Models;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Account.Github;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.DllMods.PreLoadNet;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using ICSharpCode.SharpZipLib.Tar;
using Octokit;
using OnePointUI.Avalonia.Base.Entry;
using ZstdSharp;

namespace BedrockBoot.Views.TaskItem;

/// <summary>
///     vkdx（vkd3d-proton）组件下载任务项。
///     实例渲染后端选择 Vulkan 时，启动守卫会在游戏启动前强制安装：
///     下载 Release 的 tar.zst 资产（GithubFilesDownloader 自带镜像加速），
///     只解包包内 x64 目录的文件落地到 <see cref="RenderBackend.BinDirectory" />，
///     安装完成后写版本记录。守卫必须等到本任务成功才能放行启动。
/// </summary>
public partial class TaskDownloadVkdxItem : UserControl, ITaskItem
{
    /// <summary>守卫处在阻塞启动的关键路径上，API 通道最多等这么久就转 latest 重定向解析</summary>
    private static readonly TimeSpan GuardApiTimeout = TimeSpan.FromSeconds(8);

    /// <summary>下载与解包共用同一落盘路径与目标 DLL，重叠任务必须串行执行</summary>
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);

    private readonly string _tagName;
    private Action<bool> _removeCallBack = _ => { };
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _tcs;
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
        if (progress >= 100) _taskIsCompleted = true;
        ProgressUpdated?.Invoke(this);
    }

    public TaskDownloadVkdxItem()
    {
        InitializeComponent();
    }

    public TaskDownloadVkdxItem(string tagName) : this()
    {
        _tagName = tagName;
        _taskTitle = string.Format(I18nManager.Instance["Task.Vkdx.Title.Format"], tagName);
    }

    public void Update(Action<bool> removeCallBack)
    {
        _removeCallBack = removeCallBack;
        CardTitle.Text = _taskTitle;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        Task.Run(async () =>
        {
            try
            {
                var archivePath = Path.Combine(PathsList.TempPath, $"vkd3d-proton.{_tagName}.tar.zst");
                Directory.CreateDirectory(PathsList.TempPath);

                var progressHandler = new Progress<DownloadProgress>(progress =>
                {
                    var status = string.IsNullOrEmpty(progress.Message)
                        ? $"{progress.ProgressPercentage:F1} %" : progress.Message;
                    ReportProgress(progress.ProgressPercentage, status);
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        if (ProgressBar.IsIndeterminate)
                        {
                            ProgressBar.IsIndeterminate = false;
                        }

                        ProgressBar.Value = progress.ProgressPercentage;
                        ProgressText.Text = status;
                    });
                });

                await DownloadGate.WaitAsync(token);
                try
                {
                    var assetUrl = RenderBackend.GetAssetUrl(_tagName);
                    Console.WriteLine($@"下载 vkdx 组件：{assetUrl}");

                    var downloader = new GithubFilesDownloader(
                        BedrockBoot.Core.Global.GlobalModel.Config.Data.DownloadChunkCount, 256 * 1024)
                    {
                        // 归档约 5.7MB：小于该阈值的落盘结果视为镜像返回的错误页，不接受
                        MinimumFileSize = 1024 * 1024
                    };
                    var downloaded = await downloader.DownloadAsync(assetUrl, archivePath, progressHandler, token);
                    token.ThrowIfCancellationRequested();
                    if (!downloaded) throw new IOException(I18nManager.Instance["Download.Mgr.Status.Failed"]);

                    ReportProgress(0, I18nManager.Instance["Task.Vkdx.Status.Extracting"], true);
                    await InstallFromArchiveAsync(archivePath, token);

                    MultiplayerDependencyHelper.WriteLocalVersion(RenderBackend.VersionFile,
                        "vkd3d-proton", _tagName);

                    try
                    {
                        File.Delete(archivePath);
                    }
                    catch
                    {
                    }

                    ReportProgress(100, I18nManager.Instance["Task.Vkdx.Status.Done"]);
                    _tcs?.TrySetResult(true);
                }
                finally
                {
                    DownloadGate.Release();
                }

                _removeCallBack(!token.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Console.WriteLine(@"vkdx 组件下载任务已取消");
                _tcs?.TrySetCanceled(token);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"vkdx 组件下载安装失败: {ex}");
                ShowFailure(string.Format(I18nManager.Instance["Task.Update.Error.FailFormat"], ex.Message));
                _tcs?.TrySetResult(false);
            }
        });
    }

    /// <summary>
    ///     从 tar.zst 归档提取 x64 目录的文件安装到组件 bin 目录。
    ///     只装 x64 顶层文件（d3d12.dll / d3d12core.dll），x86 与脚本一律跳过。
    /// </summary>
    private static async Task InstallFromArchiveAsync(string archivePath, CancellationToken token)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(RenderBackend.BinDirectory);

            using var fileStream = File.OpenRead(archivePath);
            using var zstdStream = new DecompressionStream(fileStream);
            using var tarIn = new TarInputStream(zstdStream, Encoding.UTF8);

            var installed = 0;
            while (tarIn.GetNextEntry() is { } entry)
            {
                token.ThrowIfCancellationRequested();
                if (entry.IsDirectory) continue;

                // 包内路径形如 vkd3d-proton-<版本>/x64/d3d12.dll：定位 x64 段取其后的相对文件名
                var name = entry.Name.Replace('\\', '/');
                const string marker = "/x64/";
                var index = name.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;

                var fileName = name[(index + marker.Length)..];
                if (fileName.Length == 0 || fileName.Contains('/')) continue;

                using (var outStream = File.Create(Path.Combine(RenderBackend.BinDirectory, fileName)))
                {
                    tarIn.CopyEntryContents(outStream);
                }

                installed++;
            }

            Console.WriteLine($@"vkdx 组件安装完成：{installed} 个文件 → {RenderBackend.BinDirectory}");

            // 两个目标 DLL 缺一不可：归档结构变化时宁可失败也不能让守卫误判已安装
            if (!RenderBackend.IsInstalled())
                throw new InvalidOperationException(
                    I18nManager.Instance["Task.Vkdx.Error.ArchiveMissingX64"]);
        });
    }

    /// <summary>切到失败状态：停止进度动画并把错误文案写到卡片上</summary>
    private void ShowFailure(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowFailure(message));
            return;
        }

        _taskProgress = 100;
        _taskStatusText = message;
        _taskIsCompleted = true;
        _taskIsIndeterminate = false;

        ProgressBar.IsIndeterminate = false;
        ProgressBar.IsVisible = false;
        ProgressText.Text = message;
        if (!ProgressText.Classes.Contains("critical"))
            ProgressText.Classes.Add("critical");

        ProgressUpdated?.Invoke(this);

        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Vkdx.Notice.FailedTitle"],
            Message = message,
            NoticeType = NoticeType.Error
        });
    }

    /// <summary>
    ///     确保组件就绪：已安装直接通过；缺失时解析最新版本（GitHub API → latest 重定向），
    ///     创建下载任务项并阻塞等待安装完成。返回 false 表示失败或用户取消，
    ///     调用方（启动守卫）必须中止启动。
    /// </summary>
    public static async Task<bool> EnsureInstalledAsync(string? knownTag = null)
    {
        if (RenderBackend.IsInstalled()) return true;

        var tag = knownTag ?? await TryGetLatestTagAsync();
        if (string.IsNullOrEmpty(tag))
        {
            Console.WriteLine(@"vkdx 组件版本解析失败，无法确定下载地址");
            return false;
        }

        try
        {
            return await StartTaskAndWait(tag);
        }
        catch (OperationCanceledException)
        {
            // 用户点了任务项的取消 = 放弃本次启动，不打失败弹窗
            return false;
        }
    }

    private static Task<bool> StartTaskAndWait(string tagName)
    {
        // 启动守卫在后台线程调用本入口，UserControl 必须在 UI 线程构造，
        // 否则样式/动画关键帧归属后台线程，绑定回调时抛跨线程访问异常
        return Dispatcher.UIThread.Invoke(() =>
        {
            GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
            {
                Title = I18nManager.Instance["Task.Vkdx.Notice.Title"],
                Message = I18nManager.Instance["Task.Vkdx.Notice.Message"],
                NoticeType = NoticeType.Info
            });

            var body = new TaskDownloadVkdxItem(tagName);
            body._tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var taskId = GlobalModel.TaskManager.AddTask(body);

            body.Update(succeeded => GlobalModel.TaskManager.RemoveTask(taskId, succeeded));
            return body._tcs!.Task;
        });
    }

    /// <summary>
    ///     解析最新 Release Tag：GitHub API（限时）→ latest 重定向的 Location。
    ///     资产名带版本号，没有版本就拼不出下载地址，两路都失败只能放弃。
    /// </summary>
    private static async Task<string?> TryGetLatestTagAsync()
    {
        // 1) GitHub API：限流/断网/超时都降级到重定向解析
        try
        {
            var apiTask = GitHubApiClient.ExecuteAsync(
                c => c.Repository.Release.GetLatest(RenderBackend.Owner, RenderBackend.Repo));

            if (await Task.WhenAny(apiTask, Task.Delay(GuardApiTimeout)) == apiTask)
                return (await apiTask)?.TagName;

            // 放弃等待，但仍挂一个续延观察异常，避免未处理的任务异常
            _ = apiTask.ContinueWith(t => { _ = t.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

            Console.WriteLine($@"vkdx 版本信息查询超时（{GuardApiTimeout.TotalSeconds:F0} 秒），改用 latest 重定向解析");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"vkdx 版本信息获取失败：{ex.Message}");
        }

        // 2) latest 重定向：普通网页请求，不消耗 API 配额
        return await TryResolveLatestTagByRedirectAsync();
    }

    private static async Task<string?> TryResolveLatestTagByRedirectAsync()
    {
        try
        {
            // 关闭自动跳转：只看第一跳的 Location，不真正去拉资产
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(LauncherHttp.Apply(handler)) { Timeout = TimeSpan.FromSeconds(15) };

            using var response = await client.SendAsync(
                new HttpRequestMessage(HttpMethod.Head, RenderBackend.VKD3D_URL + "/releases/latest"),
                HttpCompletionOption.ResponseHeadersRead);

            var location = response.Headers.Location?.ToString();
            if (string.IsNullOrEmpty(location)) return null;

            // https://github.com/{owner}/{repo}/releases/tag/{tag}
            const string marker = "/releases/tag/";
            var index = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            return index < 0
                ? null
                : Uri.UnescapeDataString(location[(index + marker.Length)..]);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"vkdx latest 重定向解析失败：{ex.Message}");
            return null;
        }
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    public bool TryCancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return false;
        _cts.Cancel();
        _removeCallBack(false);
        return true;
    }
}
