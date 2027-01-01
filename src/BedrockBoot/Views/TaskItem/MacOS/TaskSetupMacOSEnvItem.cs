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

#if OSX
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.MacOS.Models.Runtime;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Views.DialogContent.MacOS;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Items;

namespace BedrockBoot.Views.TaskItem.MacOS;

/// <summary>
///     macOS Wine 环境一键配置后台任务项，显示在右上角任务中心。
///     支持在配置弹窗与后台之间无缝切换（关闭弹窗不会取消任务）。
/// </summary>
public sealed class TaskSetupMacOSEnvItem : UserControl, ITaskItem
{
    public static readonly (string Key, string Label)[] Steps =
    [
        ("wine", "Wine Staging 11.23"),
        ("prefix", "Wine Prefix (win64)"),
        ("dxvk", "DXVK-macOS (D3D11)"),
        ("xgameruntime", "WineGDK Runtime (xgameruntime)"),
        ("xodus", "Xodus 联机认证组件"),
        ("config", "注册表与图形配置")
    ];

    private static readonly Dictionary<string, string> StepLabels =
        Steps.ToDictionary(s => s.Key, s => s.Label, StringComparer.Ordinal);

    private readonly object _stateLock = new();
    private readonly Dictionary<string, (double Percent, string Message)> _stepStates = new(StringComparer.Ordinal);
    private readonly TextBlock _titleText;
    private readonly TextBlock _statusTextBlock;
    private readonly ProgressBar _progressBar;
    private readonly Button _cancelBtn;

    private CancellationTokenSource? _cts;
    private Action<bool> _removeCallBack = _ => { };
    private double _taskProgress;
    private string _taskStatusText = "准备中...";
    private bool _taskIsCompleted;
    private bool _cancelled;

    public static TaskSetupMacOSEnvItem? Active { get; private set; }

    public bool IsRunning => !_taskIsCompleted;
    public bool IsForceReinstall { get; }
    public string? LastStepKey { get; private set; }
    public Exception? LastError { get; private set; }

    public double Progress => _taskProgress;
    public string StatusText => _taskStatusText;
    public string Title => IsForceReinstall ? "强制重装 macOS Wine 环境" : "配置 macOS Wine 环境";
    public bool IsCompleted => _taskIsCompleted;
    public bool IsIndeterminate => false;

    public event Action<ITaskItem>? ProgressUpdated;
    public event Action<string, double, string>? StepUpdated;
    public event Action<bool, bool, Exception?>? Finished;

    private TaskSetupMacOSEnvItem(bool forceReinstall)
    {
        IsForceReinstall = forceReinstall;

        if (forceReinstall)
        {
            foreach (var (key, _) in Steps)
                _stepStates[key] = (0, "等待中...");
        }
        else
        {
            var status = MacOSWineInstaller.CheckStatus();
            _stepStates["wine"] = (status.WineInstalled ? 100 : 0, status.WineInstalled ? "已就绪" : "等待中...");
            _stepStates["prefix"] = (status.PrefixReady ? 100 : 0, status.PrefixReady ? "已就绪" : "等待中...");
            _stepStates["dxvk"] = (status.DxvkInstalled ? 100 : 0, status.DxvkInstalled ? "已就绪" : "等待中...");
            _stepStates["xgameruntime"] = (status.XGameRuntimeInstalled ? 100 : 0, status.XGameRuntimeInstalled ? "已就绪" : "等待中...");
            _stepStates["xodus"] = (status.XodusInstalled ? 100 : 0, status.XodusInstalled ? "已就绪" : "等待中...");
            _stepStates["config"] = (status.ConfigReady ? 100 : 0, status.ConfigReady ? "已就绪" : "等待中...");
        }

        _titleText = new TextBlock
        {
            FontSize = 16,
            Text = Title,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _statusTextBlock = new TextBlock
        {
            Text = "准备中...",
            FontSize = 12,
            Opacity = 0.85,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        ToolTip.SetTip(_statusTextBlock, "准备中...");

        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsIndeterminate = false,
            ClipToBounds = true
        };

        var progressPanel = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        progressPanel.Children.Add(_progressBar);
        progressPanel.Children.Add(_statusTextBlock);

        var center = new StackPanel
        {
            Margin = new Thickness(15, 0, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        center.Children.Add(_titleText);
        center.Children.Add(progressPanel);

        var icon = new FontIcon
        {
            Glyph = "\uE895",
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4, 4, 0, 0),
            FontSize = 28
        };

        _cancelBtn = new Button
        {
            Width = 32,
            Height = 32
        };
        _cancelBtn.Classes.Add("NoBorder");
        _cancelBtn.Content = new FontIcon
        {
            Glyph = "\uE711",
            Foreground = Brushes.OrangeRed,
            FontSize = 16
        };
        _cancelBtn.Click += (_, _) => TryCancel();

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
        };
        Grid.SetColumn(icon, 0);
        Grid.SetColumn(center, 1);
        Grid.SetColumn(_cancelBtn, 2);
        grid.Children.Add(icon);
        grid.Children.Add(center);
        grid.Children.Add(_cancelBtn);

        var card = new BorderCard
        {
            Content = grid,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(card, "点击查看安装详情");
        card.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed &&
                e.Source is Avalonia.Controls.Control source &&
                !IsDescendantOf(source, _cancelBtn))
            {
                OpenSetupDialog();
            }
        };

        Content = card;
    }

    private static bool IsDescendantOf(Avalonia.Controls.Control source, Avalonia.Controls.Control ancestor)
    {
        for (Avalonia.Controls.Control? cur = source; cur != null; cur = cur.Parent as Avalonia.Controls.Control)
        {
            if (ReferenceEquals(cur, ancestor))
                return true;
        }
        return false;
    }

    private static void OpenSetupDialog()
    {
        DialogHost.Show(new DialogInfo
        {
            Title = "一键配置 macOS Wine 环境",
            Content = new DialogSetupMacOSEnvContent()
        });
    }

    public Dictionary<string, (double Percent, string Message)> SnapshotSteps()
    {
        lock (_stateLock)
            return new Dictionary<string, (double, string)>(_stepStates, StringComparer.Ordinal);
    }

    public static TaskSetupMacOSEnvItem StartOrAttach(bool forceReinstall)
    {
        if (Active is { IsRunning: true } existing)
            return existing;

        var item = new TaskSetupMacOSEnvItem(forceReinstall);
        Active = item;

        var taskId = GlobalModel.TaskManager.AddTask(item);
        item.Start(succeeded => GlobalModel.TaskManager.RemoveTask(taskId, succeeded));
        return item;
    }

    private void Start(Action<bool> removeCallBack)
    {
        _removeCallBack = removeCallBack;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await MacOSWineInstaller.SetupAllAsync(
                    (key, percent, message) =>
                    {
                        var clamped = Math.Clamp(percent, 0, 100);
                        double overall;
                        lock (_stateLock)
                        {
                            LastStepKey = key;
                            _stepStates[key] = (clamped, message);
                            overall = _stepStates.Values.Sum(v => v.Percent) / Steps.Length;
                        }

                        var label = StepLabels.GetValueOrDefault(key, key);
                        var summary = $"{label} · {message}";

                        Dispatcher.UIThread.Post(() =>
                        {
                            _taskProgress = overall;
                            _taskStatusText = summary;
                            _progressBar.Value = overall;
                            _statusTextBlock.Text = summary;
                            ToolTip.SetTip(_statusTextBlock, summary);
                            ProgressUpdated?.Invoke(this);
                            StepUpdated?.Invoke(key, clamped, message);
                        });
                    },
                    IsForceReinstall,
                    token);

                Dispatcher.UIThread.Post(() =>
                {
                    _taskProgress = 100;
                    _taskStatusText = "配置完成！";
                    _taskIsCompleted = true;
                    _progressBar.Value = 100;
                    _statusTextBlock.Text = _taskStatusText;
                    _cancelBtn.IsEnabled = false;
                    if (ReferenceEquals(Active, this)) Active = null;
                    ProgressUpdated?.Invoke(this);
                    Finished?.Invoke(true, false, null);

                    GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
                    {
                        Title = "macOS Wine 环境配置完成",
                        Message = "所有组件已就绪，现在可以直接启动游戏了。",
                        NoticeType = NoticeType.Success
                    });

                    _removeCallBack(true);
                });
            }
            catch (OperationCanceledException)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _taskStatusText = "已取消";
                    _taskIsCompleted = true;
                    _statusTextBlock.Text = _taskStatusText;
                    _cancelBtn.IsEnabled = false;
                    if (ReferenceEquals(Active, this)) Active = null;
                    ProgressUpdated?.Invoke(this);
                    Finished?.Invoke(false, true, null);
                    _removeCallBack(false);
                });
            }
            catch (Exception ex)
            {
                LastError = ex;
                Dispatcher.UIThread.Post(() =>
                {
                    _taskProgress = 100;
                    _taskStatusText = $"失败：{ex.Message}";
                    _taskIsCompleted = true;
                    _progressBar.IsVisible = false;
                    _statusTextBlock.Text = _taskStatusText;
                    _statusTextBlock.Foreground = Brushes.OrangeRed;
                    ToolTip.SetTip(_statusTextBlock, ex.Message);
                    if (ReferenceEquals(Active, this)) Active = null;
                    ProgressUpdated?.Invoke(this);
                    Finished?.Invoke(false, false, ex);

                    GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
                    {
                        Title = "macOS Wine 环境配置失败",
                        Message = ex.Message,
                        NoticeType = NoticeType.Error
                    });
                });
            }
        }, token);
    }

    public bool TryCancel()
    {
        if (_cts == null || _cancelled || _taskIsCompleted) return false;
        _cancelled = true;
        _cts.Cancel();
        return true;
    }
}
#endif
