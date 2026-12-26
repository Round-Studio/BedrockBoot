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
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Integration;
using BedrockLauncher.Core;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskIntegrationPackItem : UserControl, ITaskItem
{
    private readonly CancellationTokenSource _cts = new();

    public double Progress { get; private set; }
    public string StatusText { get; private set; } = "";
    public string Title { get; private set; } = "";
    public bool IsCompleted { get; private set; }
    public bool IsIndeterminate { get; private set; } = true;
    public event Action<ITaskItem>? ProgressUpdated;

    public TaskIntegrationPackItem()
    {
        InitializeComponent();
    }

    internal static void Install(IntegrationInstall request, BuildInfo build, string url, bool useCache, Action changeSource)
    {
        Start(false, request.Name, (progress, token) => IntegrationInstaller.InstallAsync(request, progress, token,
            (gameProgress, ct) => TaskDownloadGameItem.InstallForPackAsync(build, url, useCache, request.Folder,
                request.Name, gameProgress, ct, changeSource)));
    }

    internal static void Start(bool export, string name, Func<IProgress<IntegrationProgress>, CancellationToken, Task> work)
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var item = new TaskIntegrationPackItem();
            var title = Localizer.Get(export ? "Instance.Controls.ExportPack.Title" : "Task.IntegrationPack.Notice.Title");
            item.CardTitle.Text = item.Title = $"{title} · {name}";
            item.ProgressText.Text = item.StatusText = Localizer.Get("Integration.Queued");
            if (export) item.TaskIcon.Glyph = "\uF012";
            _ = item.RunAsync(export, name, work);
        });
    }

    private async Task RunAsync(bool export, string name, Func<IProgress<IntegrationProgress>, CancellationToken, Task> work)
    {
        var manager = GlobalModel.TaskManager;
        var id = manager.AddTask(this);
        var succeeded = false;
        try
        {
            ShowNotice(NoticeType.Info);
            // 在 UI 线程创建 Progress，只有工作委托在后台执行。进度到 100 也要等任务真正返回。
            var progress = new Progress<IntegrationProgress>(UpdateProgress);
            var token = _cts.Token;
            await Task.Run(() => work(progress, token), token);
            token.ThrowIfCancellationRequested();
            succeeded = true;

            MainProgressBar.Value = Progress = 100;
            ProgressText.Text = StatusText = Localizer.Get(export ? "Instance.Pack.Export.Success" : "Task.IntegrationPack.Status.Completed");
            ShowNotice(NoticeType.Success);
        }
        catch (OperationCanceledException ex) when (_cts.IsCancellationRequested || ex.CancellationToken.IsCancellationRequested)
        {
            ProgressText.Text = StatusText = Localizer.Get("Integration.Cancelled");
            ShowNotice(NoticeType.Info);
            return;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{Title}: {ex}");
            ProgressText.Text = StatusText = ex.Message;
#if WINDOWS
            if (!export && BedrockBoot.Windows.Models.Game.UwpPackageConflict.IsMatch(ex))
            {
                Helper.UwpUninstallDialog.ShowInstallConflict(name);
                return;
            }
#endif
            ShowNotice(NoticeType.Error);
            return;
        }
        finally
        {
            IsCompleted = true;
            CancelButton.IsEnabled = false;
            MainProgressBar.IsIndeterminate = IsIndeterminate = false;
            ProgressUpdated?.Invoke(this);
            manager.RemoveTask(id, succeeded);
            _cts.Dispose();
        }

        if (!export) MainManager.RefreshVersionLists();
    }

    private void UpdateProgress(IntegrationProgress value)
    {
        if (IsCompleted || _cts.IsCancellationRequested || !double.IsFinite(value.Progress) || value.Progress < Progress)
            return;

        MainProgressBar.IsIndeterminate = IsIndeterminate = false;
        MainProgressBar.Value = Progress = Math.Clamp(value.Progress, 0, 100);
        ProgressText.Text = StatusText = Localizer.Get("Task.IntegrationPack.Status.Format", Progress, value.Message);
        ProgressUpdated?.Invoke(this);
    }

    private void ShowNotice(NoticeType type) => GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
    {
        Title = Title,
        Message = StatusText,
        NoticeType = type
    });

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => TryCancel();

    public bool TryCancel()
    {
        if (!Dispatcher.UIThread.CheckAccess()) return Dispatcher.UIThread.Invoke(TryCancel);
        if (IsCompleted || _cts.IsCancellationRequested) return false;

        CancelButton.IsEnabled = false;
        ProgressText.Text = StatusText = Localizer.Get("Task.Game.Status.Cancelling");
        _cts.Cancel();
        ProgressUpdated?.Invoke(this);
        return true;
    }
}
