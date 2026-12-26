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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack.CurseForge;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Archive;
using BedrockBoot.Models.Pack.Game.ResourcePack;
using BedrockBoot.Service.Download;
using OnePointUI.Avalonia.Base.Entry;
using Round.SDK.Helper;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskDownloadCurseForgeResourceItem : UserControl, ITaskItem
{
    public TaskDownloadCurseForgeResourceItem()
    {
        InitializeComponent();
    }

    public TaskDownloadCurseForgeResourceItem(CurseForgeResponse.ModFile modFile) : this()
    {
        ModFile = modFile;
        _taskTitle = string.Format(I18nManager.Instance["Task.CurseForge.Title.Format"], ModFile.DisplayName);
        Update();
    }

    public CurseForgeResponse.ModFile ModFile { get; set; }
    public Action CallBack { get; set; }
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
        ProgressUpdated?.Invoke(this);
    }

    public void Update()
    {
        CardTitle.Text = _taskTitle;
    }

    public async Task Download(string savePath, VersionConfig? version = null)
    {
        using var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        var token = cancellation.Token;
        using var download = new MultiThreadDownloader
        {
            AdditionalHeaders = new Dictionary<string, string>
            {
                { "x-api-key", GlobalKeys.CurseForgeApiKey }
            }
        };

        try
        {
            var url = new Uri(ModFile.DownloadUrl).AbsoluteUri.Replace("edge.forgecdn.net", "mediafilez.forgecdn.net");
            var speedCalculator = new DownloadSpeedCalculator();
            var progress = new Progress<DownloadProgress>(p =>
            {
                if (_cts == null || !CancelBtn.IsEnabled) return;
                ReportProgress(p.ProgressPercentage, string.Format(I18nManager.Instance["Task.CurseForge.Status.Progress"], p.ProgressPercentage));
                DownloadProgressBar.Update(p, showSpeed: false);
                MainText.Text = StatusText;
                var bytesPerSecond = speedCalculator.UpdateSpeed(p.DownloadedBytes, p.TotalBytes);
                MainSpeedText.Text = string.Format(I18nManager.Instance["Common.Unit.Speed"], SizeHelper.FormatBytes(bytesPerSecond));
            });

            if (!await download.DownloadAsync(url, savePath, progress, token) || token.IsCancellationRequested) return;

            if (version == null)
            {
                ResourceNotice.Downloaded(ModFile.DisplayName);
            }
            else
            {
                CancelBtn.IsEnabled = false;
                DownloadProgressBar.IsIndeterminate = true;
                MainText.Text = I18nManager.Instance["Task.CurseForge.Status.Importing"];
                MainSpeedText.Text = string.Empty;
                ReportProgress(Progress, MainText.Text, true);
                var imported = await Task.Run(() =>
                {
                    if (savePath.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase))
                        return new ArchiveCheck(version).TryImportWorldPack(savePath);
                    var manager = new ResourcePackManager(version);
                    manager.GetAllPack();
                    return manager.TryAddRangePacks([savePath]);
                });
                if (!imported)
                {
                    ResourceNotice.Failed(ModFile.DisplayName);
                    return;
                }
                ResourceNotice.Installed(ModFile.DisplayName);
            }
            token.ThrowIfCancellationRequested();
            _taskIsCompleted = true;
            ReportProgress(100, I18nManager.Instance[version == null ? "Resource.Notice.Downloaded" : "Resource.Notice.Installed"]);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            ResourceNotice.Failed(ModFile.DisplayName, ex);
        }
        finally
        {
            _cts = null;
            CallBack?.Invoke();
        }
    }

    public static void Download(CurseForgeResponse.ModFile modFile, string savePath, VersionConfig version = null)
    {
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.CurseForge.Notice.Title"],
            Message = string.Format(I18nManager.Instance["Task.CurseForge.Notice.Added"], modFile.DisplayName),
            NoticeType = NoticeType.Info
        });

        var body = new TaskDownloadCurseForgeResourceItem(modFile);
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.CallBack = () => GlobalModel.TaskManager.RemoveTask(tuid, body.IsCompleted);
        _ = body.Download(savePath, version); // 使用丢弃符号明确表示异步调用
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    public bool TryCancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return false;
        _cts.Cancel();
        return true;
    }
}