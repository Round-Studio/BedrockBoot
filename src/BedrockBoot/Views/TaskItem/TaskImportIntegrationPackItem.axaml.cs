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
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Integration;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskImportIntegrationPackItem : UserControl, ITaskItem
{
    private CancellationTokenSource? _cts;
    private double _taskProgress;
    private string _taskStatusText = "";
    private string _taskTitle = "";
    private bool _taskIsCompleted;
    private bool _taskIsIndeterminate;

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

    public TaskImportIntegrationPackItem()
    {
        InitializeComponent();
    }

    public TaskImportIntegrationPackItem(
        string filePath,
        string installFolder,
        string installName) : this()
    {
        _taskTitle = string.Format(I18nManager.Instance["Task.IntegrationPack.Status.Format"], 0, I18nManager.Instance["Task.IntegrationPack.Notice.Added"]);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        Task.Run(async () =>
        {
            var installer = new IntegrationInstaller(filePath);
            installer.IntegrationProgress = new Progress<InstallIntegrationProgress>(progress =>
            {
                var text = string.Format(I18nManager.Instance["Task.IntegrationPack.Status.Format"],
                    progress.Progress, progress.Message);

                Dispatcher.UIThread.Invoke(() =>
                {
                    MainText.Text = text;
                });

                if (progress.Status == InstallIntegrationProgressType.GetUrl)
                {
                    ReportProgress(0, text);
                    Dispatcher.UIThread.Invoke(() => { InsGetUrlBar.IsIndeterminate = true; });
                }

                if (progress.Status == InstallIntegrationProgressType.DownloadingFile)
                {
                    ReportProgress(progress.Progress * 0.35, text);
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        InsGetUrlBar.IsIndeterminate = false;
                        InsGetUrlBar.Value = 100;
                        InsDownGameBar.Value = (int)progress.Progress;
                    });
                }

                if (progress.Status == InstallIntegrationProgressType.DownloadedFile)
                {
                    ReportProgress(35 + progress.Progress * 0.15, text);
                    Dispatcher.UIThread.Invoke(() => { InsMergeBar.Value = (int)progress.Progress; });
                }

                if (progress.Status == InstallIntegrationProgressType.Installing)
                {
                    ReportProgress(50 + progress.Progress * 0.25, text);
                    Dispatcher.UIThread.Invoke(() => { InsUnZipBar.Value = (int)progress.Progress; });
                }

                if (progress.Status == InstallIntegrationProgressType.Installed ||
                    progress.Status == InstallIntegrationProgressType.Uninstalling)
                {
                    ReportProgress(75 + progress.Progress * 0.25, text);
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        InsUnZipBar.Value = 100;
                        InsInstallGameBar.Value = (int)progress.Progress;
                    });
                }

                if (progress.Status == InstallIntegrationProgressType.Success)
                {
                    _ = BedrockBoot.Models.Helper.StorageRefresh.InstalledAsync(installFolder, installName);
                    ReportProgress(100, text);
                    Dispatcher.UIThread.Invoke(() => { InsInstallGameBar.Value = (int)progress.Progress; });
                    SuccessCallBack?.Invoke();
                }

                if (progress.Status == InstallIntegrationProgressType.Failed)
                {
                    // 此前 Failed 状态没有任何处理：任务永远停在进行中，
                    // 用户既看不到失败原因，任务也无法从列表消失
                    ReportProgress(100, text);
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        MainProgressBar.IsIndeterminate = false;
                        MainProgressBar.Value = 0;
                        MainText.Text = progress.Message;
#if WINDOWS
                        if (progress.IsUwpPackageConflict)
                        {
                            Console.WriteLine(progress.Message);
                            Helper.UwpUninstallDialog.ShowInstallConflict(installName);
                            return;
                        }
#endif
                        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
                        {
                            Title = I18nManager.Instance["Task.IntegrationPack.Notice.Title"],
                            Message = progress.Message,
                            NoticeType = NoticeType.Error
                        });
                    });
                    Dispatcher.UIThread.Post(() =>
                    {
                        MainProgressBar.IsIndeterminate = false;
                        MainProgressBar.Value = 0;
                    });
                    SuccessCallBack?.Invoke();
                }
            });
            try
            {
                await installer.BeginInstaller(installFolder, installName, token);
            }
            catch (Exception ex)
            {
                // BeginInstaller 抛异常（损坏包/版本不存在等）时任务会永远卡在进行中，
                // 这里按 Failed 状态的处理方式通知用户并移除任务项
                Console.WriteLine($@"整合包导入失败: {ex}");
                var text = string.Format(I18nManager.Instance["Task.IntegrationPack.Status.Format"], 0, ex.Message);
                ReportProgress(100, text);
                Dispatcher.UIThread.Invoke(() =>
                {
                    MainProgressBar.IsIndeterminate = false;
                    MainProgressBar.Value = 0;
                    MainText.Text = ex.Message;

                    GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
                    {
                        Title = I18nManager.Instance["Task.IntegrationPack.Notice.Title"],
                        Message = ex.Message,
                        NoticeType = NoticeType.Error
                    });
                });
                Dispatcher.UIThread.Post(() =>
                {
                    MainProgressBar.IsIndeterminate = false;
                    MainProgressBar.Value = 0;
                });
                SuccessCallBack?.Invoke();
            }
        });
    }

    public Action? SuccessCallBack { get; set; }

    public static void Install(
        string filePath,
        string installFolder,
        string installName)
    {
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.IntegrationPack.Notice.Title"],
            Message = I18nManager.Instance["Task.IntegrationPack.Notice.Added"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskImportIntegrationPackItem(filePath, installFolder, installName);
        var tuid = GlobalModel.TaskManager.AddTask(body);
        body.SuccessCallBack = () => { GlobalModel.TaskManager.RemoveTask(tuid); };
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    public bool TryCancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return false;
        _cts.Cancel();
        SuccessCallBack?.Invoke();
        return true;
    }
}