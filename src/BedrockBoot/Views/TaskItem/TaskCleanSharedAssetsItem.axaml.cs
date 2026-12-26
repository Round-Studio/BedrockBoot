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
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Task;
using OnePointUI.Avalonia.Base.Entry;
using Round.SDK.Helper;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskCleanSharedAssetsItem : UserControl, ITaskItem
{
    private const string Key = "Settings.Universal.Cache.";
    private static readonly HashSet<string> Active = new(CacheFiles.PathComparer);
    private readonly CancellationTokenSource _stop = new();
    public double Progress { get; private set; }
    public string StatusText => ProgressText.Text ?? string.Empty;
    public string Title => CardTitle.Text ?? string.Empty;
    public bool IsCompleted { get; private set; }
    public bool IsIndeterminate => ProgressBar.IsIndeterminate;
    public event Action<ITaskItem>? ProgressUpdated;

    public TaskCleanSharedAssetsItem()
    {
        InitializeComponent();
        CardTitle.Text = Localizer.Get(Key + "CleanUnused");
        ProgressText.Text = Localizer.Get(Key + "CheckingReferences");
    }

    internal static bool IsRunning(string root) => Active.Contains(root);

    internal static async Task StartAsync(SharedAssetStorage.Preview preview)
    {
        if (preview.Unused.Count == 0 || !Active.Add(preview.Root)) return;
        var item = new TaskCleanSharedAssetsItem();
        item.RootPath.Text = preview.Root;
        var manager = GlobalModel.TaskManager;
        var id = manager.AddTask(item);
        var succeeded = false;
        try
        {
            succeeded = await item.RunAsync(preview);
        }
        finally
        {
            manager.RemoveTask(id, succeeded);
            item._stop.Dispose();
            Active.Remove(preview.Root);
            await BedrockBoot.Models.Helper.StorageRefresh.AssetsAsync(preview.Root);
        }
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        if (IsCompleted) return;
        CancelButton.IsEnabled = false;
        _stop.Cancel();
    }

    private async Task<bool> RunAsync(SharedAssetStorage.Preview preview)
    {
        var type = NoticeType.Success;
        try
        {
            IProgress<(int Done, int Total)> progress = new Progress<(int Done, int Total)>(value =>
            {
                if (IsCompleted) return;
                Progress = value.Done * 100d / value.Total;
                ProgressBar.IsIndeterminate = false;
                ProgressBar.Value = Progress;
                ProgressText.Text = Localizer.Get(Key + "CleanProgress", value.Done, value.Total);
                ProgressUpdated?.Invoke(this);
            });
            var result = await Task.Run(() => SharedAssetStorage.Clean(preview, _stop.Token,
                (done, total) => progress.Report((done, total))));
            var message = Localizer.Get(Key + "Result", result.Removed, SizeHelper.FormatBytes(result.Bytes), result.Skipped);
            if (result.Cancelled) message = Localizer.Get(Key + "CleanCancelled") + " " + message;
            if (result.Cancelled || result.Skipped > 0) type = NoticeType.Warning;
            ProgressText.Text = message;
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            type = NoticeType.Info;
            ProgressText.Text = Localizer.Get(Key + "CleanCancelled");
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            type = NoticeType.Warning;
            ProgressText.Text = Localizer.Get(Key + "CleanBlocked");
        }

        IsCompleted = true;
        CancelButton.IsEnabled = false;
        ProgressBar.IsIndeterminate = false;
        ProgressBar.Value = Progress = 100;
        ProgressUpdated?.Invoke(this);
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = Title,
            Message = StatusText,
            NoticeType = type
        });
        return type == NoticeType.Success;
    }
}
