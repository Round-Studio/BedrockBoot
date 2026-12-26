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
using Avalonia.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Config;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Standard.Enum.Type.Progress.Steps;
using BedrockBoot.Models.Pack.Game.Instance;
using BedrockBoot.Models.Pack.Game.ShareData;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskUpdateInstanceItem : UserControl, ITaskItem
{
    private readonly VersionConfig _versionConfig;
    private readonly BuildInfo _buildInfo;
    private readonly string _selectedUrl;
    private double _taskProgress;
    private string _taskStatusText = "";
    private string _taskTitle = "";
    private bool _taskIsCompleted;
    private bool _taskIsIndeterminate;
    private bool _updateFailed;
    private double _shareProgress;
    private int _shareProgressPosted;

    /// <summary>
    ///     实例所在目录是否启用了资源共享。启用时更新完成后要多一步「合并共享资源」，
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
        if (progress >= 100) _taskIsCompleted = true;

        void UpdateBar()
        {
            MainProgressBar.IsIndeterminate = isIndeterminate;
            if (!isIndeterminate) MainProgressBar.Value = progress;
        }

        if (Dispatcher.UIThread.CheckAccess())
            UpdateBar();
        else
            Dispatcher.UIThread.Post(UpdateBar);

        ProgressUpdated?.Invoke(this);
    }

    public TaskUpdateInstanceItem()
    {
        InitializeComponent();
    }

    public TaskUpdateInstanceItem(VersionConfig versionConfig, BuildInfo buildInfo, string selectedUrl) : this()
    {
        _versionConfig = versionConfig;
        _buildInfo = buildInfo;
        _selectedUrl = selectedUrl;
        _taskTitle = string.Format(I18nManager.Instance["Task.InstanceUpdate.Title.Format"], _versionConfig.Info.VersionName, _buildInfo.ID);
        HasShareData = DetectShareData();
    }

    public void Start(Action<bool> completed)
    {
        CardTitle.Text = _taskTitle;
        HasShareData = DetectShareData();

        var progress = new Progress<InstanceUpdateProgress>(p =>
        {
            Dispatcher.UIThread.Invoke(() => UpdateProgress(p));
        });

        var updater = new InstanceUpdater(_versionConfig)
        {
            ChooseDownloadUrl = _ => _selectedUrl,
            Progress = progress
        };

        Task.Run(async () =>
        {
            try
            {
                await updater.UpdateAsync(_buildInfo);
            }
            catch (Exception ex)
            {
                _updateFailed = true;
                Dispatcher.UIThread.Invoke(() =>
                {
                    MainText.Text = string.Format(I18nManager.Instance["Task.InstanceUpdate.Error.Format"], ex.Message);
                });
                DialogHost.Show(new DialogInfo()
                {
                    Title = I18nManager.Instance["Task.InstanceUpdate.Error.Title"],
                    Content = ex,
                    CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
                });
            }

            // 更新成功后与安装实例一致：所在目录启用了资源共享就合并共享资源，
            // 在 completed 回调之前完成，任务卡片移除时实例已经是合并后的状态
            if (!_updateFailed) MigrateShareData();

            Dispatcher.UIThread.Invoke(() =>
            {
                MainProgressBar.IsIndeterminate = false;
                MainProgressBar.Value = 100;

                if (!_updateFailed)
                {
                    MainText.Text = I18nManager.Instance["Task.InstanceUpdate.Status.Completed"];
                    MainSpeedText.Text = "";
                    ReportProgress(100, I18nManager.Instance["Task.InstanceUpdate.Status.Completed"]);
                }
            });
            completed?.Invoke(!_updateFailed);
        });
    }

    /// <summary>
    ///     读取实例所在游戏根目录的资源共享开关。不落盘，避免在没启用过的目录里凭空写出一份配置
    /// </summary>
    private bool DetectShareData()
    {
        try
        {
            // VersionsRootPath = 游戏根目录（实例目录上两级），与安装侧 ResolveGamePath 的结果一致
            var gameRoot = _versionConfig.VersionsRootPath;
            if (string.IsNullOrEmpty(gameRoot)) return false;

            var configFile = Path.Combine(gameRoot, "config", "BedrockBoot2", "config.json");
            return new ConfigEntity<GameFolderConfig>(configFile, false).Data.IsEnableShareData;
        }
        catch (Exception e)
        {
            Console.WriteLine($@"[ShareData] Failed to read share data config: {e.Message}");
            return false;
        }
    }

    /// <summary>
    ///     更新成功后检测所在目录是否启用资源共享，启用了则按新版本重建引索并把资源文件合并进公共对象库。
    ///     合并失败不影响「游戏已更新」的结论，只提示错误
    /// </summary>
    private void MigrateShareData()
    {
        try
        {
            HasShareData = DetectShareData();
            if (!HasShareData) return;

            // 更新后版本号变了，VersionHash 也跟着变；InstanceUpdater 只改了 Info 没刷新运行时字段，
            // 直接用旧哈希会拿旧版本的引索迁移新 data，必须重新读配置拿到新哈希
            var instance = GameInfoHelper.GetVersionConfig(_versionConfig.VersionPath!);
            if (instance == null || instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return;

            Dispatcher.UIThread.Invoke(() =>
            {
                InsShareDataPanel.IsVisible = true;
                InsShareDataBar.Value = 0;
            });

            new ShareCore(instance.VersionsRootPath).MigrateInstanceToShareData(instance, UpdateShareProgress);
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

    private static void ShowNotice(string message, NoticeType type)
    {
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.InstanceUpdate.Title"],
            Message = message,
            NoticeType = type
        });
    }

    private void UpdateProgress(InstanceUpdateProgress p)
    {
        MainText.Text = p.Message;
        MainSpeedText.Text = p.Detailed;

        switch (p.Step)
        {
            case InstanceUpdateStep.DeleteOld:
                InsDelBar.IsIndeterminate = false;
                InsDelBar.Value = p.Progress;
                ReportProgress(StageProgress(p.Progress * 0.25), p.Message);
                break;
            case InstanceUpdateStep.Download:
                InsDownBar.IsIndeterminate = false;
                InsDownBar.Value = p.Progress;
                ReportProgress(StageProgress(25 + p.Progress * 0.25), p.Message);
                break;
            case InstanceUpdateStep.UnZip:
                InsUnZipBar.IsIndeterminate = false;
                InsUnZipBar.Value = p.Progress;
                ReportProgress(StageProgress(50 + p.Progress * 0.25), p.Message);
                break;
            case InstanceUpdateStep.UWPRegistering:
                InsRegBar.IsIndeterminate = false;
                InsRegBar.Value = p.Progress;
                ReportProgress(StageProgress(75 + p.Progress * 0.25), p.Message);
                break;
            case InstanceUpdateStep.UpdateFinish:
                // 不在这里收尾：启用了资源共享时后面还有「合并共享资源」一步，
                // 卡片移除和 100% 都推迟到 Start 里合并完成后处理
                ReportProgress(StageProgress(100), p.Message);
                break;
        }
    }
}
