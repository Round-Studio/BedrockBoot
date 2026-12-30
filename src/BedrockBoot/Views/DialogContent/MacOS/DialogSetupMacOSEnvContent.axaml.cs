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
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DialogContent.MacOS;

public partial class DialogSetupMacOSEnvContent : UserControl
{
    private static readonly (string Key, string Label)[] Steps =
    [
        ("wine", "Wine Staging 11.23"),
        ("prefix", "Wine Prefix (win64)"),
        ("dxvk", "DXVK-macOS (D3D11)"),
        ("xgameruntime", "WineGDK Runtime (xgameruntime)"),
        ("xodus", "Xodus 联机认证组件"),
        ("config", "注册表与图形配置")
    ];

    private readonly Dictionary<string, TextBlock> _statusTexts = new();
    private readonly Dictionary<string, ProgressBar> _progressBars = new();
    private ProgressRing _headerRing = null!;
    private TextBlock _headerText = null!;
    private ProgressBar _headerProgress = null!;
    private TextBlock _errorText = null!;
    private Button _installBtn = null!;
    private Button _reinstallBtn = null!;
    private Button _closeBtn = null!;
    private CancellationTokenSource? _cts;
    private bool _running;

    public DialogSetupMacOSEnvContent()
    {
        InitializeComponent();
        BuildUI();
        RefreshStatus();
        DetachedFromVisualTree += (_, _) =>
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        };
    }

    private void BuildUI()
    {
        var root = new StackPanel
        {
            Spacing = 12,
            MinWidth = 600,
            MaxWidth = 680
        };

        // Top status header
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*")
        };

        _headerRing = new ProgressRing
        {
            Width = 32,
            Height = 32,
            Margin = new Thickness(0, 0, 12, 0),
            IsVisible = false,
            Background = Brushes.Transparent
        };
        Grid.SetColumn(_headerRing, 0);

        var headerRight = new StackPanel
        {
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        _headerText = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Text = "检查 macOS Wine 运行环境...",
            TextWrapping = TextWrapping.Wrap
        };
        _headerProgress = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        headerRight.Children.Add(_headerText);
        headerRight.Children.Add(_headerProgress);
        Grid.SetColumn(headerRight, 1);

        header.Children.Add(_headerRing);
        header.Children.Add(headerRight);
        root.Children.Add(header);

        // Component rows
        var rows = new StackPanel { Spacing = 10 };
        foreach (var (key, label) in Steps)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("210,140,*"),
                ColumnSpacing = 12
            };

            var nameText = new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(nameText, 0);

            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                MinWidth = 0,
                Width = 140,
                HorizontalAlignment = HorizontalAlignment.Left,
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(bar, 1);

            var statusText = new TextBlock
            {
                Text = "未安装",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(statusText, 2);

            row.Children.Add(nameText);
            row.Children.Add(bar);
            row.Children.Add(statusText);
            rows.Children.Add(row);

            _progressBars[key] = bar;
            _statusTexts[key] = statusText;
        }
        root.Children.Add(rows);

        // Error text
        _errorText = new TextBlock
        {
            IsVisible = false,
            Foreground = Brushes.OrangeRed,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 560
        };
        root.Children.Add(_errorText);

        // Buttons
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0)
        };

        _installBtn = new Button
        {
            Content = "一键安装 / 修复",
            Padding = new Thickness(14, 6),
            MinHeight = 32
        };
        _installBtn.Classes.Add("Accent");
        _installBtn.Click += (_, _) => StartSetup(false);

        _reinstallBtn = new Button
        {
            Content = "强制重装",
            Padding = new Thickness(14, 6),
            MinHeight = 32
        };
        _reinstallBtn.Click += (_, _) => StartSetup(true);

        _closeBtn = new Button
        {
            Content = "关闭",
            Padding = new Thickness(14, 6),
            MinHeight = 32
        };
        _closeBtn.Click += (_, _) =>
        {
            if (_running)
            {
                _cts?.Cancel();
            }
            DialogHost.Close();
        };

        buttons.Children.Add(_installBtn);
        buttons.Children.Add(_reinstallBtn);
        buttons.Children.Add(_closeBtn);
        root.Children.Add(buttons);

        Content = root;
    }

    private void RefreshStatus()
    {
#if OSX
        var status = BedrockBoot.MacOS.Models.Runtime.MacOSWineInstaller.CheckStatus();
        SetRow("wine", status.WineInstalled ? 100 : 0, status.WineInstalled ? "已就绪" : "未安装", status.WineInstalled);
        SetRow("prefix", status.PrefixReady ? 100 : 0, status.PrefixReady ? "已就绪" : "未安装", status.PrefixReady);
        SetRow("dxvk", status.DxvkInstalled ? 100 : 0, status.DxvkInstalled ? "已就绪" : "未安装", status.DxvkInstalled);
        SetRow("xgameruntime", status.XGameRuntimeInstalled ? 100 : 0, status.XGameRuntimeInstalled ? "已就绪" : "未安装", status.XGameRuntimeInstalled);
        SetRow("xodus", status.XodusInstalled ? 100 : 0, status.XodusInstalled ? "已就绪" : "未安装（推荐）", status.XodusInstalled);
        SetRow("config", status.ConfigReady ? 100 : 0, status.ConfigReady ? "已就绪" : "未安装", status.ConfigReady);

        var done = (status.WineInstalled ? 1 : 0)
                   + (status.PrefixReady ? 1 : 0)
                   + (status.DxvkInstalled ? 1 : 0)
                   + (status.XGameRuntimeInstalled ? 1 : 0)
                   + (status.XodusInstalled ? 1 : 0)
                   + (status.ConfigReady ? 1 : 0);
        var requiredMissing = (status.WineInstalled ? 0 : 1)
                              + (status.PrefixReady ? 0 : 1)
                              + (status.DxvkInstalled ? 0 : 1)
                              + (status.XGameRuntimeInstalled ? 0 : 1)
                              + (status.ConfigReady ? 0 : 1);
        _headerProgress.Value = done * 100.0 / Steps.Length;
        _headerText.Text = status.IsReady
            ? status.XodusInstalled
                ? $"macOS Wine 环境与 Xodus 联机组件已就绪（{status.WineBinaryPath}）"
                : $"macOS Wine 基础环境已就绪（建议安装 Xodus 联机组件）"
            : $"检测到 {requiredMissing} 项必选组件待配置，点击下方按钮一键安装。";
#else
        _headerText.Text = "此功能仅适用于 macOS。";
        _installBtn.IsEnabled = false;
        _reinstallBtn.IsEnabled = false;
#endif
    }

    public void StartSetup(bool forceReinstall = false)
    {
#if OSX
        if (_running) return;
        _running = true;
        _errorText.IsVisible = false;
        _errorText.Text = string.Empty;
        _installBtn.IsEnabled = false;
        _reinstallBtn.IsEnabled = false;
        _headerRing.IsVisible = true;
        _headerProgress.IsIndeterminate = false;
        _headerText.Text = forceReinstall ? "正在强制重新安装 macOS Wine 环境..." : "正在一键配置 macOS Wine 环境...";

        if (forceReinstall)
        {
            foreach (var (key, _) in Steps)
                SetRow(key, 0, "等待中...", false);
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        string? lastKey = null;

        _ = Task.Run(async () =>
        {
            try
            {
                await BedrockBoot.MacOS.Models.Runtime.MacOSWineInstaller.SetupAllAsync(
                    (key, percent, message) =>
                    {
                        lastKey = key;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (_progressBars.TryGetValue(key, out var bar))
                            {
                                bar.IsIndeterminate = false;
                                bar.Value = Math.Clamp(percent, 0, 100);
                            }
                            if (_statusTexts.TryGetValue(key, out var txt))
                            {
                                txt.Text = message;
                                ToolTip.SetTip(txt, message);
                                txt.Foreground = percent >= 100
                                    ? Brushes.LightGreen
                                    : Application.Current?.ActualThemeVariant.ToString() == "Light"
                                        ? Brushes.Black
                                        : Brushes.White;
                            }

                            _headerText.Text = message;
                            UpdateOverallProgress();
                        });
                    },
                    forceReinstall,
                    token);

                Dispatcher.UIThread.Post(() =>
                {
                    _headerProgress.IsIndeterminate = false;
                    _headerProgress.Value = 100;
                    _headerRing.IsVisible = false;
                    _headerText.Text = "配置完成！现在可以直接启动游戏了。";
                    _running = false;
                    _installBtn.IsEnabled = true;
                    _reinstallBtn.IsEnabled = true;
                });
            }
            catch (OperationCanceledException)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _headerProgress.IsIndeterminate = false;
                    _headerRing.IsVisible = false;
                    _headerText.Text = "已取消配置。";
                    _running = false;
                    _installBtn.IsEnabled = true;
                    _reinstallBtn.IsEnabled = true;
                });
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (lastKey != null && _statusTexts.TryGetValue(lastKey, out var txt))
                    {
                        txt.Text = "失败";
                        txt.Foreground = Brushes.OrangeRed;
                    }
                    if (lastKey != null && _progressBars.TryGetValue(lastKey, out var bar))
                        bar.IsIndeterminate = false;

                    _headerProgress.IsIndeterminate = false;
                    _headerRing.IsVisible = false;
                    _headerText.Text = "配置失败，请查看下方错误信息后重试。";
                    _errorText.Text = ex.Message;
                    _errorText.IsVisible = true;
                    _running = false;
                    _installBtn.IsEnabled = true;
                    _reinstallBtn.IsEnabled = true;
                });
            }
        }, token);
#endif
    }

    private void SetRow(string key, double value, string text, bool ok)
    {
        if (_progressBars.TryGetValue(key, out var bar))
        {
            bar.IsIndeterminate = false;
            bar.Value = value;
        }
        if (_statusTexts.TryGetValue(key, out var txt))
        {
            txt.Text = text;
            txt.Foreground = ok ? Brushes.LightGreen : Brushes.Gray;
        }
    }

    private void UpdateOverallProgress()
    {
        double sum = 0;
        foreach (var (key, _) in Steps)
        {
            if (_progressBars.TryGetValue(key, out var bar))
                sum += bar.Value;
        }
        _headerProgress.IsIndeterminate = false;
        _headerProgress.Value = sum / Steps.Length;
    }
}
