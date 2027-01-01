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
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Views.Helper;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DialogContent.Linux;
using BedrockBoot.Views.Windows.SubWindows;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskLaunchGameItem : UserControl, ITaskItem
{
    private readonly CancellationTokenSource _cancellationTokenSource;
    public bool IsCancel;
    private bool _exitedNormally;
    public Action LaunchCompleted;
    private Process MinecraftProcess;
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

    public TaskLaunchGameItem()
    {
        InitializeComponent();
    }

    public TaskLaunchGameItem(VersionConfig info) : this()
    {
        VersionInfo = info;
        _cancellationTokenSource = new CancellationTokenSource();
        _taskTitle = string.Format(I18nManager.Instance["Task.Launch.Title.Format"], info.Info.VersionName);
    }

    public VersionConfig VersionInfo { get; set; }

    public void Launch(Action launchCompleted)
    {
        if (VersionInfo.Config.IsEditModel)
            EditModule.IsVisible = true;

        LaunchCompleted = launchCompleted;
        // 标题国际化
        CardTitle.Text = _taskTitle;

        Task.Run(async () =>
        {
            ILauncher? lc = null;
            var stage = LaunchStage.PreLoad;
            try
            {
                if (IsCancel) return;

                Dispatcher.UIThread.Invoke(() =>
                {
                    LaunchProgressBar.IsIndeterminate = false;
                    CancelBtn.IsEnabled = true;
                });

#if WINDOWS
                // PreLoad.NET 组件缺失时阻塞等待下载完成，不可用则取消启动（严格守卫）
                ReportProgress(0, "PreLoad.NET...");
                if (!await PreLoadDependencyHelper.EnsureComponentReadyAsync())
                {
                    Dispatcher.UIThread.Post(() => LaunchCompleted?.Invoke());
                    return;
                }

                // 渲染后端选 Vulkan 的实例必须先装好 vkdx（vkd3d-proton）组件才能启动：
                // 缺失时创建下载任务并阻塞等待，失败或用户取消则中止启动
                if (VersionInfo.Config.VisualConfig.RenderBackend == RenderBackend.Vulkan)
                {
                    ReportProgress(0, "vkdx...");
                    if (!await TaskDownloadVkdxItem.EnsureInstalledAsync())
                    {
                        Dispatcher.UIThread.Post(() => LaunchCompleted?.Invoke());
                        return;
                    }
                }

                // 启动游戏前检测一次 UWP 依赖，用户取消则结束本任务
                stage = LaunchStage.Dependencies;
                if (!await UwpDependenceLaunchGuard.CheckBeforeLaunchAsync())
                {
                    Dispatcher.UIThread.Post(() => LaunchCompleted?.Invoke());
                    return;
                }
#endif

                if (IsCancel) return;
                stage = LaunchStage.Prepare;
                lc = PlatformCore.CreateLauncher(VersionInfo);

#if WINDOWS
                // 设置迁移回调 - 这里的对话框内容已全部国际化
                lc.OnMigration = () =>
                {
                    LaunchCompleted?.Invoke();

                    Dispatcher.UIThread.Invoke(() =>
                    {
                        DialogHost.Show(new DialogInfo
                        {
                            Title = I18nManager.Instance["Task.Launch.Migration.Title"],
                            Content = I18nManager.Instance["Task.Launch.Migration.Content"],
                            CloseButtonText = I18nManager.Instance["Task.Launch.Migration.Action.Start"],
                            PrimaryButtonText = I18nManager.Instance["Task.Launch.Migration.Action.Later"],
                            CloseAction = () =>
                            {
                                DialogHost.Show(new DialogInfo
                                {
                                    Title = I18nManager.Instance["Task.Launch.Migration.View.Title"],
                                    Content = new DialogMigrationGameRootConfigContent(VersionInfo)
                                });
                            }
                        });
                    });
                };

                // 设置进度更新回调
                lc.UpdateProgress = (status, percentage) =>
                {
                    ReportProgress(percentage, string.Format(I18nManager.Instance["Task.Launch.Status.Progress"], percentage, status));
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        LaunchProgressText.Text = string.Format(I18nManager.Instance["Task.Launch.Status.Progress"],
                            percentage, status);
                        LaunchProgressBar.Value = percentage;
                    });
                };
#endif

#if LINUX || OSX
                lc.NoRunTool = () =>
                {
                    DialogHost.Show(new DialogInfo()
                    {
                        Content = I18nManager.Instance["Task.Launch.Proton.Content"],
                        Title = I18nManager.Instance["Task.Launch.Proton.Title"],
                        CloseButtonText = I18nManager.Instance["Task.Launch.Proton.Download"],
                        PrimaryButtonText = I18nManager.Instance["Task.Launch.Proton.Exit"],
                        AccountButton = DialogButtons.CloseButton,
                        PrimaryAction = () =>
                        {
                            Console.WriteLine("用户不同意下载 ProtonGDK，正在退出启动器...");
                            Environment.Exit(0);
                        },
                        CloseAction = () =>
                        {
                            var dialog = new DialogDownloadProtonGDKContent();
                            DialogHost.Show(new DialogInfo()
                            {
                                Content = dialog,
                                Title = I18nManager.Instance["Task.Launch.Proton.DownloadComponent"]
                            });
                            dialog.Download();
                        }
                    });
                };
#endif

                lc.UpdateProgressText = text =>
                {
                    Dispatcher.UIThread.Invoke(() => { LaunchProgressText.Text = text; });
                };

                lc.SetProgressIndeterminate = isIndeterminate =>
                {
                    Dispatcher.UIThread.Invoke(() => { LaunchProgressBar.IsIndeterminate = isIndeterminate; });
                };

                lc.LaunchCompleted = () =>
                {
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        if (!IsCancel && MinecraftProcess != null)
                        {
                            try { _exitedNormally = MinecraftProcess.HasExited && MinecraftProcess.ExitCode == 0; }
                            catch (InvalidOperationException) { }
                            catch (System.ComponentModel.Win32Exception) { }
                        }
                        LaunchCompleted?.Invoke();
                        if (MinecraftProcess != null && !IsCancel && !GlobalModel.MainWindow.IsWindowActive)
                            PlatformCore.Notice!.SentNotice(I18nManager.Instance["Task.Launch.GameExited.Title"], string.Format(I18nManager.Instance["Task.Launch.GameExited.Message"], VersionInfo.Info.VersionName));
                    });
                };

                lc.Launched = process =>
                {
                    MinecraftProcess = process;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (IsCancel || process == null || MinecraftProcess != process) return;
                        LaunchProgressBar.IsIndeterminate = false;
                        LaunchProgressBar.Value = 100;
                        TaskSuccessCard.ShowStatusCheck(LaunchIcon);
                    });
                };

                await lc.LaunchGame();
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (IsCancel) return;
                    LaunchCompleted?.Invoke();
                    if (!LaunchFailureDialog.IsUserCancellation(ex))
                        LaunchFailureDialog.Show(lc?.Stage ?? stage, ex);
                });
            }
        });
    }

/*#if WINDOWS
    private void WatchOverlay(Process process)
    {
        OverlayWindow? fallback = null;

        // 监视器属于本次启动，而非某个旧窗。游戏内叠层 Reset 后仍可恢复桌面回退。
        bool UpdateOverlay()
        {
            try
            {
                if (!IsCancel && Core.Global.GlobalModel.Config.Data.IsOpenGameLayering && !process.HasExited)
                {
                    if (OverlayWindow.IsGameOverlayReady(process.Id))
                    {
                        fallback?.Close();
                    }
                    else if (fallback == null)
                    {
                        fallback = new OverlayWindow(process, VersionInfo.Info.Version, VersionInfo);
                        fallback.Closed += (_, _) => fallback = null;
                        fallback.Show();
                    }

                    return true;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // 进程已释放或无法查询，停止监视，避免继续占用快捷键。
                Console.WriteLine($"停止监视游戏叠层：{ex.Message}");
            }

            fallback?.Close();
            return false;
        }

        if (UpdateOverlay())
            DispatcherTimer.Run(UpdateOverlay, TimeSpan.FromMilliseconds(300));
    }
#endif*/

    public static void Launch(VersionConfig gameInfo)
    {
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Launch.Notice.Title"],
            Message = string.Format(I18nManager.Instance["Task.Launch.Notice.Added"], gameInfo.Info.VersionName),
            NoticeType = NoticeType.Info
        });

        var body = new TaskLaunchGameItem(GameInfoHelper.GetVersionConfig(gameInfo.VersionPath));
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.Launch(() => { GlobalModel.TaskManager.RemoveTask(tuid, body._exitedNormally && !body.IsCancel); });
    }

    private void CancelBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    /// <summary>终止启动任务：置取消标记并杀掉游戏进程（退出启动器场景靠这里收掉游戏）</summary>
    public bool TryCancel()
    {
        if (IsCancel) return false;

        IsCancel = true;
        _cancellationTokenSource?.Cancel();

        if (MinecraftProcess != null && !MinecraftProcess.HasExited)
            try
            {
                MinecraftProcess.Kill(true);
            }
            catch
            {
                /* Ignore */
            }

        MinecraftProcess?.Dispose();
        MinecraftProcess = null;

        LaunchCompleted?.Invoke();
        return true;
    }
}