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
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Models.Global;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;

namespace BedrockBoot.Views.TaskItem;

/// <summary>
///     LeviLamina 安装任务项：清单竞速 + 三件套（本体/PreLoader/运行时）并行下载解压。
///     进度全部呈现在任务列表卡片里，不再占用 DialogHost。
/// </summary>
public partial class TaskInstallLeviLaminaItem : UserControl, ITaskItem
{
    private readonly VersionConfig _instance;
    private readonly string _version;

    // 每个下载文件一行的 UI 引用：下载线程只写行内进度，不直接碰控件
    private readonly Dictionary<string, DownloadBar> _fileBars = new();
    private readonly Dictionary<string, TextBlock> _filePercents = new();

    // 三件套权重均分；单文件进度按权重折算进总进度
    private readonly Dictionary<string, double> _fileProgress = new();
    private readonly object _lock = new();

    public TaskInstallLeviLaminaItem()
    {
        InitializeComponent();
    }

    public TaskInstallLeviLaminaItem(VersionConfig instance, string version) : this()
    {
        _instance = instance;
        _version = version;
        Title = string.Format(I18nManager.Instance["Task.LeviLamina.Title.Version.Format"], version);
        CardTitle.Text = Title;
    }

    /// <summary>
    ///     静态入口：入队安装任务并启动。游戏安装接力与手动安装共用。
    /// </summary>
    public static void Install(VersionConfig instance, string version)
    {
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Task.LeviLamina.Notice.Title"],
            Message = I18nManager.Instance["Task.LeviLamina.Notice.Added"],
            NoticeType = NoticeType.Info
        });

        var body = new TaskInstallLeviLaminaItem(instance, version);
        var tuid = GlobalModel.TaskManager.AddTask(body);

        body.Install(() => Dispatcher.UIThread.Post(() =>
        {
            GlobalModel.TaskManager.RemoveTask(tuid);

            GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
            {
                Title = I18nManager.Instance["Task.LeviLamina.Notice.Title"],
                Message = body._failed
                    ? I18nManager.Instance["Task.LeviLamina.Notice.Failed"]
                    : I18nManager.Instance["Task.LeviLamina.Notice.Success"],
                NoticeType = body._failed ? NoticeType.Error : NoticeType.Success
            });
        }));
    }

    private bool _failed;

    public async void Install(Action? onCompleted = null)
    {
        try
        {
            // 清单竞速 + 三件套并行下载解压，进度经回调上报；总进度 = 各文件进度的平均值
            _failed = !await LeviLamina.InstallVersionCoreAsync(_instance, _version, (name, transfer) =>
            {
                var percent = transfer.ProgressPercentage;
                EnsureFileRow(name);
                lock (_lock) _fileProgress[name] = percent;
                ReportFile(name, transfer);
                ReportOverall();
            });
        }
        catch (Exception ex)
        {
            _failed = true;
            Console.WriteLine($@"LeviLamina 安装失败: {ex.Message}");
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_failed) _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(_instance.VersionPath);
            CardTitle.Text = _failed
                ? I18nManager.Instance["Task.LeviLamina.Notice.Failed"]
                : I18nManager.Instance["Task.LeviLamina.Status.Completed"];
            IsCompleted = true;
        });

        onCompleted?.Invoke();
    }

    // 按需建行（首个进度回调时），布局与 TaskUpdateLeviModsItem 一致：上行名字+百分比、下行进度条。
    // 控件必须整体在 UI 线程创建——Avalonia 控件构造即绑定所属线程，
    // 下载线程 new 出来后再 Post 挂树会在 InheritanceParent 赋值时炸线程校验
    private void EnsureFileRow(string name)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            BuildFileRow(name);
            return;
        }

        Dispatcher.UIThread.Invoke(() => BuildFileRow(name));
    }

    private void BuildFileRow(string name)
    {
        // 字典登记（快，持锁）与控件创建/挂树（UI 线程）分开，
        // 避免持锁跨线程 Invoke：锁被下载线程占着等 UI、UI 又等锁时互卡
        lock (_lock)
        {
            if (_fileBars.ContainsKey(name)) return;
            _fileBars[name] = null!; // 占位防并发重复建行
            _filePercents[name] = null!;
        }

        var nameText = new TextBlock
        {
            Text = name,
            FontSize = 12,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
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

        var row = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Vertical,
            Margin = new Avalonia.Thickness(0, 0, 0, 6)
        };

        row.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { nameText, percent }
        });
        Grid.SetColumn(percent, 1);
        row.Children.Add(bar);

        _fileBars[name] = bar;
        _filePercents[name] = percent;

        FileProgressList.Children.Add(row);
    }

    private void ReportFile(string name, BedrockBoot.Standard.Entity.Progress.DownloadProgress transfer)
    {
        var text = $"{transfer.ProgressPercentage:F0}%";
        Dispatcher.UIThread.Post(() =>
        {
            if (_fileBars.TryGetValue(name, out var bar) && bar != null)
            {
                bar.Update(transfer);
            }

            if (_filePercents.TryGetValue(name, out var percent) && percent != null) percent.Text = text;
        });
    }

    private void SetFileFailed(string name)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_filePercents.TryGetValue(name, out var percent) && percent != null)
            {
                percent.Text = I18nManager.Instance["Download.Mgr.Status.Failed"];
                percent.Foreground = Brushes.Red;
            }
        });
    }

    private void ReportOverall()
    {
        double overall;
        lock (_lock)
        {
            if (_fileProgress.Count == 0) return;
            overall = _fileProgress.Values.Average();
        }

        Progress = overall;
        Dispatcher.UIThread.Post(() =>
        {
            OverallBar.IsIndeterminate = false;
            OverallBar.Value = overall;
        });
    }

    public double Progress { get; set; }
    public string StatusText { get; set; }
    public string Title { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsIndeterminate { get; set; }
    public event Action<ITaskItem>? ProgressUpdated;
}
