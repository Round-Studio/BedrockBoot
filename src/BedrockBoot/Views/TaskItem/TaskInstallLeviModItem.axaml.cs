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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity.Progress;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Task;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;

namespace BedrockBoot.Views.TaskItem;

/// <summary>
///     LeviLamina 模组（llmod）安装任务项：LipClient 管线 + source.json 收尾，
///     进度呈现在任务列表卡片里，不再占用 DialogHost。
/// </summary>
public partial class TaskInstallLeviModItem : UserControl, ITaskItem
{
    private readonly string _instanceRootPath = "";
    private readonly string _installString = "";
    private readonly string _manifestUrl = "";
    private readonly string _displayName = "";
    private LipClient? _client;
    private bool _failed;

    public TaskInstallLeviModItem()
    {
        InitializeComponent();
    }

    /// <param name="displayName">任务卡与通知里展示的名字（模组名或 id）。</param>
    public TaskInstallLeviModItem(
        string instanceRootPath, string installString, string manifestUrl, string displayName) : this()
    {
        _instanceRootPath = instanceRootPath;
        _installString = installString;
        _manifestUrl = manifestUrl;
        _displayName = displayName;

        Title = string.Format(I18nManager.Instance["Task.LeviModInstall.Title.Format"], displayName);
        CardTitle.Text = Title;
    }

    public async void Install(Action? onCompleted = null)
    {
        try
        {
            _client = new LipClient(_instanceRootPath) { ManifestUrl = _manifestUrl };

            _client.ProgressWithTransfer += (progress, transfer) =>
            {
                Progress = progress;
                Dispatcher.UIThread.Post(() =>
                {
                    ProgressBar.IsIndeterminate = false;
                    if (transfer != null) ProgressBar.Update(transfer);
                    else ProgressBar.Value = progress;
                    ProgressText.Text = $"{progress:F0}%";
                });
            };

            await _client.InstallAsync(_installString);

            // 安装落地后收尾：写来源标记 .bb/source.json（安装即绑定，检查更新免匹配）+ 拉取图标；失败不影响安装结果
            // tooth 部分即远端 id；变体标签(#xxx)与版本(@x.y.z)都不参与目录名
            var tooth = _installString.Split('@')[0].Split('#')[0];
            if (!string.IsNullOrEmpty(tooth))
                await LeviModInstallFinalizer.FinalizeAsync(_instanceRootPath, tooth, null);
            _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(_instanceRootPath);
        }
        catch (Exception ex)
        {
            _failed = true;
            Console.WriteLine($@"安装模组 {_displayName} 失败: {ex.Message}");
        }

        Dispatcher.UIThread.Post(() =>
        {
            CardTitle.Text = _failed
                ? string.Format(I18nManager.Instance["Task.LeviModInstall.Status.Failed.Format"], _displayName)
                : I18nManager.Instance["Task.LeviModInstall.Status.Completed"];
            IsCompleted = true;
        });

        onCompleted?.Invoke();
    }

    /// <summary>
    ///     静态入口：入队 llmod 安装任务并启动。下载页安装路径用。
    /// </summary>
    public static void Install(
        string instanceRootPath, string installString, string manifestUrl, string displayName)
    {
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.LeviModInstall.Notice.Title"],
            Message = I18nManager.Instance["Task.LeviModInstall.Notice.Added"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskInstallLeviModItem(instanceRootPath, installString, manifestUrl, displayName);
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.Install(() => Dispatcher.UIThread.Post(() =>
        {
            GlobalModel.TaskManager.RemoveTask(tuid, !body._failed);

            GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
            {
                Title = I18nManager.Instance[body._failed ? "Task.LeviModInstall.Notice.Title" : "Task.LeviModInstall.Notice.Success"],
                Message = body._failed
                    ? string.Format(I18nManager.Instance["Task.LeviModInstall.Status.Failed.Format"], displayName)
                    : displayName,
                NoticeType = body._failed ? NoticeType.Error : NoticeType.Success
            });
        }));
    }

    private CancellationTokenSource? _packCancellation;

    internal static TaskInstallLeviModItem CreateForPack(CancellationTokenSource cancellation)
    {
        var item = new TaskInstallLeviModItem
        {
            _packCancellation = cancellation,
            Title = I18nManager.Instance["Integration.Mods"],
            StatusText = I18nManager.Instance["Integration.Queued"],
            IsIndeterminate = true
        };
        item.CardTitle.Text = item.Title;
        item.CancelButton.IsVisible = item.ModProgressList.IsVisible = true;
        return item;
    }

    internal void UpdatePackProgress(double value, string status, bool finished = false)
    {
        if (IsCompleted) return;
        Progress = Math.Clamp(value, 0, 100);
        StatusText = status;
        ProgressText.Text = $"{Progress:F0}%";
        ProgressBar.IsIndeterminate = IsIndeterminate = false;
        ProgressBar.Value = Progress;
        if (finished)
        {
            IsCompleted = true;
            CancelButton.IsEnabled = false;
            _packCancellation = null;
        }
        ProgressUpdated?.Invoke(this);
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => TryCancel();

    public bool TryCancel()
    {
        if (_packCancellation == null || _packCancellation.IsCancellationRequested || IsCompleted) return false;
        _packCancellation.Cancel();
        return true;
    }

    public double Progress { get; set; }
    public string StatusText { get; set; } = "";
    public string Title { get; set; } = "";
    public bool IsCompleted { get; set; }
    public bool IsIndeterminate { get; set; }
    public event Action<ITaskItem>? ProgressUpdated;
}
