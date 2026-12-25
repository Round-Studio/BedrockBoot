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
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Task;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskUpdateLeviModsItem : UserControl, ITaskItem
{
    private readonly VersionConfig _instance;
    private readonly List<ModUpdateInfo> _mods;

    // 每个模组一行的 UI 引用：更新线程只写行内进度，不直接碰控件
    private DownloadBar[] _modBars = Array.Empty<DownloadBar>();
    private TextBlock[] _modPercents = Array.Empty<TextBlock>();
    private TextBlock[] _modNames = Array.Empty<TextBlock>();

    public TaskUpdateLeviModsItem()
    {
        InitializeComponent();
    }

    public TaskUpdateLeviModsItem(VersionConfig instance, List<ModUpdateInfo> mods) : this()
    {
        _instance = instance;
        _mods = mods;
        CardTitle.Text = string.Format(I18nManager.Instance["Task.LeviModUpdate.Title.Format"], mods.Count);
        BuildModRows();
    }

    /// <summary>
    ///     每个模组一组独立进度条，行序与并行任务索引一致。
    ///     布局：上行 = 模组名（左）+ 进度文本（右），下行 = 进度条占满。
    /// </summary>
    private void BuildModRows()
    {
        var count = _mods.Count;
        _modBars = new DownloadBar[count];
        _modPercents = new TextBlock[count];
        _modNames = new TextBlock[count];

        for (var i = 0; i < count; i++)
        {
            var name = new TextBlock
            {
                Text = _mods[i].LocalName,
                FontSize = 12,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                // 过长的模组名截断，避免把右侧百分比挤走
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var bar = new DownloadBar
            {
                IsIndeterminate = true
            };

            var percent = new TextBlock
            {
                Text = "",
                FontSize = 12,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                Opacity = 0.7
            };

            _modNames[i] = name;
            _modBars[i] = bar;
            _modPercents[i] = percent;

            var row = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Vertical,
                // 组间距与游戏下载项内部节奏一致：进度条下沿留 8，组间留 6
                Margin = new Avalonia.Thickness(0, 0, 0, 6)
            };

            // 上行：Grid 左名字右百分比，名字与进度条贴紧
            row.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { name, percent }
            });
            Grid.SetColumn(percent, 1);

            // 下行：进度条占满整行
            row.Children.Add(bar);

            ModProgressList.Children.Add(row);
        }
    }

    /// <summary>
    ///     并行启动所有模组更新：每个模组独立 LipClient 管线 + 独立进度条；
    ///     总进度 = 各模组进度的平均值（每个模组恒只贡献 0~100，不存在越界）。
    /// </summary>
    public void Install(Action? onCompleted = null)
    {
        var total = Math.Max(1, _mods.Count);
        var innerProgress = new double[total];
        var finished = 0;
        var failed = 0;
        var lockObj = new object();

        void ReportOverall()
        {
            double overall;
            lock (lockObj)
            {
                overall = innerProgress.Average();
            }

            Progress = overall;
            Title = string.Format(I18nManager.Instance["Task.LeviModUpdate.Title.Format"], _mods.Count);

            Dispatcher.UIThread.Post(() =>
            {
                OverallBar.IsIndeterminate = false;
                OverallBar.Value = overall;
            });
        }

        void ReportMod(int index, BedrockBoot.Standard.Entity.Progress.DownloadProgress? transfer)
        {
            var value = 0d;
            lock (lockObj)
                value = innerProgress[index];

            var bar = _modBars[index];
            var percent = _modPercents[index];

            Dispatcher.UIThread.Post(() =>
            {
                bar.IsIndeterminate = false;
                if (transfer != null) bar.Update(transfer);
                else bar.Value = value;
                percent.Text = $"{value:F0}%";
            });
        }

        var tasks = _mods.Select((info, index) => Task.Run(async () =>
        {
            try
            {
                // 更新走与安装页一致的 LipClient 管线：安装串不带 #label，由 LipClient 自选 client 变体
                var client = new LipClient(_instance.VersionPath!);
                client.ProgressWithTransfer += (p, transfer) =>
                {
                    lock (lockObj)
                        innerProgress[index] = Math.Clamp(p, 0, 100);
                    ReportMod(index, transfer);
                    ReportOverall();
                };

                var targetVersion = string.IsNullOrEmpty(info.RemoteVersion)
                    ? info.LocalVersion
                    : info.RemoteVersion;

                await client.InstallAsync($"{info.Matched?.Id}@{targetVersion}");

                // 成功后记录新版本号，并做安装收尾（刷新 source.json 版本记录 + 拉取图标）
                info.LocalVersion = targetVersion;
                await LeviModInstallFinalizer.FinalizeAsync(_instance.VersionPath!, info.Matched?.Id ?? "", targetVersion);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                Console.WriteLine($@"更新模组 {info.LocalName} 失败: {ex.Message}");
            }
            finally
            {
                // 只标记完成；进度值由 LipClient 的回调自己推到 100，避免双重计数
                Interlocked.Increment(ref finished);
                ReportOverall();
            }
        })).ToArray();

        // UpdateTaskScheduler 保证收尾回调在 UI 线程执行：
        // onCompleted 里会动 TaskManager 与模组列表，跨线程会崩
        _ = Task.WhenAll(tasks).ContinueWith(completed =>
        {
            if (failed < total) _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(_instance.VersionPath);
            // 完成态写进标题（总进度文本已去掉）；失败数一并呈现
            CardTitle.Text = failed > 0
                ? string.Format(I18nManager.Instance["Task.LeviModUpdate.Status.DoneWithFailed"], failed)
                : I18nManager.Instance["Task.LeviModUpdate.Status.Completed"];
            IsCompleted = true;

            onCompleted?.Invoke();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public double Progress { get; set; }
    public string StatusText { get; set; }
    public string Title { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsIndeterminate { get; set; }
    public event Action<ITaskItem>? ProgressUpdated;
}
