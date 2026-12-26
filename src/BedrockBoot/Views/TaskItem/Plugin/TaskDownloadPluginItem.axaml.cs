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
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity.Pack.Market;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Plugin;
using BedrockBoot.Plugin;
using BedrockBoot.Service.Download;
using Octokit;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.TaskItem.Plugin;

public partial class TaskDownloadPluginItem : UserControl, ITaskItem
{
    private readonly Release _release;
    private readonly MarketResponse.PluginInfo _pluginInfo;
    public Action? Finish;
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

    public TaskDownloadPluginItem()
    {
        InitializeComponent();
    }
    
    public TaskDownloadPluginItem(Release release, MarketResponse.PluginInfo pluginInfo):this()
    {
        _release = release;
        _pluginInfo = pluginInfo;
        _taskTitle = string.Format(I18nManager.Instance["Task.Plugin.Title.Format"], _pluginInfo.Username, _pluginInfo.PluginName);
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        throw new System.NotImplementedException();
    }

    public async void Install(Action finish)
    {
        Finish = finish;
        try
        {
            if (_release.Assets.Count == 0)
            {
                ResourceNotice.Failed(_pluginInfo.PluginName);
                return;
            }

            // 多个附件并行下载时保留总进度，每个文件单独显示区间和速度。
            var bars = _release.Assets.Select(asset =>
            {
                if (_release.Assets.Count == 1) return ProgressBar;
                var bar = new DownloadBar { IsIndeterminate = true };
                SourceListBox.Children.Add(new TextBlock { Text = asset.Name, FontSize = 12 });
                SourceListBox.Children.Add(bar);
                return bar;
            }).ToArray();
            var percentages = new double[_release.Assets.Count];
            var downloads = _release.Assets.Select((asset, index) =>
            {
                var progress = new Progress<DownloadProgress>(p =>
                {
                    if (IsCompleted) return;
                    percentages[index] = p.ProgressPercentage;
                    var total = percentages.Average();
                    ReportProgress(total, $"{total:F2} %");
                    ProgressText.Text = StatusText;
                    bars[index].Update(p);
                    if (bars.Length > 1) ProgressBar.Value = total;
                    ProgressBar.IsIndeterminate = false;
                });
                return DownloadPackageAsync(asset, progress);
            });

            var packages = await Task.WhenAll(downloads);
            foreach (var package in packages)
                await PluginLoader.InstallPackageAsync(package);

            _taskIsCompleted = true;
            ReportProgress(100, I18nManager.Instance["Resource.Notice.Installed"]);
            ResourceNotice.Installed(_pluginInfo.PluginName);
        }
        catch (Exception ex)
        {
            ResourceNotice.Failed(_pluginInfo.PluginName, ex);
        }
        finally
        {
            Finish?.Invoke();
        }
    }

    private async Task<string> DownloadPackageAsync(ReleaseAsset asset, IProgress<DownloadProgress> progress)
    {
        var folder = Path.Combine(PathsList.TempPath, Guid.NewGuid().ToString("N"));
        var assetName = Path.GetFileName(asset.BrowserDownloadUrl);
        var downloaded = Path.Combine(folder, assetName);
        var downloader = new GithubFilesDownloader { ExpectedFileSize = asset.Size > 0 ? asset.Size : null };
        if (!await downloader.DownloadAsync(asset.BrowserDownloadUrl, downloaded, progress))
            throw new IOException(I18nManager.Instance["Download.Mgr.DownloadFailed"]);

        var config = PluginHelper.ReadPackConfig(downloaded);
        var package = Path.Combine(folder, $"{_pluginInfo.Username}.{_pluginInfo.PluginName}@{config.PackVersion}({assetName}).rplck");
        File.Move(downloaded, package);
        return package;
    }

    public static void Install(Release release, MarketResponse.PluginInfo pluginInfo)
    {
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.Plugin.Notice.Title"],
            Message = I18nManager.Instance["Task.Plugin.Notice.Message"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskDownloadPluginItem(release, pluginInfo);
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.Install(() => { GlobalModel.TaskManager.RemoveTask(tuid, body.IsCompleted); });
    }
}