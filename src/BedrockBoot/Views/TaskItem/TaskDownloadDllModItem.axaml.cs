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
using System.Threading.Tasks;
using Avalonia.Controls;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods;
using BedrockBoot.Models.Pack.Search;
using BedrockBoot.Service.Download;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskDownloadDllModItem : UserControl, ITaskItem
{
    private readonly VersionConfig _instance;
    private readonly ModFile _modFile;

    public TaskDownloadDllModItem()
    {
        InitializeComponent();
    }

    public TaskDownloadDllModItem(VersionConfig instance, ModFile modFile) : this()
    {
        _instance = instance;
        _modFile = modFile;
        CardTitle.Text = string.Format(I18nManager.Instance["Task.DllMod.Title.Format"], modFile.FileName);
    }

    public async void Install(Action? onCompleted = null)
    {
        var installer = new DllModsInstaller(_instance, _modFile);
        installer.Progress = new Progress<BedrockBoot.Standard.Entity.Progress.DownloadProgress>(progress =>
        {
            if (IsCompleted) return;
            ProgressBar.Value = progress.ProgressPercentage;
            ProgressBar.IsIndeterminate = false;
            ProgressText.Text = $"{progress.ProgressPercentage:F2} %";
            Progress = progress.ProgressPercentage;
            Title = string.Format(I18nManager.Instance["Task.DllMod.Title.Format"], _modFile.FileName);
        });

        try
        {
            await Task.Run(installer.Install);
            _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(_instance.VersionPath);
            ProgressBar.Value = 100;
            ProgressText.Text = I18nManager.Instance["Resource.Notice.Installed"];
            IsCompleted = true;
            ResourceNotice.Installed(_modFile.FileName);
        }
        catch (Exception ex)
        {
            ResourceNotice.Failed(_modFile.FileName, ex);
        }
        finally
        {
            onCompleted?.Invoke();
        }
    }

    public static void Install(VersionConfig instance, ModFile modFile)
    {
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.DllMod.Notice.Title"],
            Message = I18nManager.Instance["Task.DllMod.Notice.Message"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskDownloadDllModItem(instance, modFile);
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.Install(() => { GlobalModel.TaskManager.RemoveTask(tuid); });
    }

    public double Progress { get; set; }
    public string StatusText { get; set; }
    public string Title { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsIndeterminate { get; set; }
    public event Action<ITaskItem>? ProgressUpdated;
}