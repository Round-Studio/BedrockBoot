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
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Models.Game;
using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Views.Pages.OverlayPage;

public partial class OverlayMain : UserControl
{
    private static readonly IBrush RunningBadgeBackground = new SolidColorBrush(Color.Parse("#2E6CCB5F"));
    private static readonly IBrush RunningBadgeForeground = new SolidColorBrush(Color.Parse("#8CE980"));
    private static readonly IBrush ExitedBadgeBackground = new SolidColorBrush(Color.Parse("#2EFF5555"));
    private static readonly IBrush ExitedBadgeForeground = new SolidColorBrush(Color.Parse("#FF7B7B"));

    private readonly DispatcherTimer _dispatcherTimer;

    private Process? _targetProcess;
    private VersionConfig? _versionConfig;
    private GameProcessMonitor? _monitor;
    private Action? _closeOverlay;
    private DateTime? _killConfirmDeadline;
    private DateTime? _feedbackClearDeadline;

    public OverlayMain()
    {
        InitializeComponent();

        _dispatcherTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _dispatcherTimer.Tick += DispatcherTimer_Tick;
        _dispatcherTimer.Start();

        CpuChartCanvas.SizeChanged += (_, _) => RefreshMonitor();
        MemoryChartCanvas.SizeChanged += (_, _) => RefreshMonitor();

        UpdateTime();
    }

    public void AttachContext(
        Process targetProcess,
        string expectedVersion,
        VersionConfig? versionConfig,
        Action closeOverlay)
    {
        _monitor?.Dispose();
        _targetProcess = targetProcess;
        _versionConfig = versionConfig;
        _closeOverlay = closeOverlay;
        _monitor = new GameProcessMonitor(targetProcess);

        var instanceLabel = versionConfig?.Info?.VersionName;
        InstanceNameText.Text = string.IsNullOrWhiteSpace(instanceLabel)
            ? $"Minecraft {expectedVersion}"
            : $"{instanceLabel} ({expectedVersion})";

        var folderPath = versionConfig?.VersionPath;
        OpenFolderBtn.IsEnabled = !string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath);

        if (!_dispatcherTimer.IsEnabled)
            _dispatcherTimer.Start();

        RefreshMonitor();
    }

    public void Detach()
    {
        _dispatcherTimer.Stop();
        _monitor?.Dispose();
        _monitor = null;
        _targetProcess = null;
        _closeOverlay = null;
    }

    private void DispatcherTimer_Tick(object? sender, EventArgs e)
    {
        UpdateTime();
        UpdateTransientStates();
        RefreshMonitor();
    }

    private void UpdateTime()
    {
        if (TimeBlock != null)
            TimeBlock.Text = DateTime.Now.ToString("HH:mm:ss");
    }

    private void UpdateTransientStates()
    {
        var now = DateTime.UtcNow;

        if (_killConfirmDeadline.HasValue && now >= _killConfirmDeadline.Value)
        {
            _killConfirmDeadline = null;
            KillGameText.Text = I18nManager.Instance["Overlay.Actions.KillGame"];
        }

        if (_feedbackClearDeadline.HasValue && now >= _feedbackClearDeadline.Value)
        {
            _feedbackClearDeadline = null;
            ActionFeedbackText.IsVisible = false;
            ActionFeedbackText.Text = string.Empty;
        }
    }

    private void RefreshMonitor()
    {
        if (_monitor is null)
            return;

        var snapshot = _monitor.Sample();

        PidText.Text = $"PID: {snapshot.ProcessId}";
        UptimeText.Text = FormatUptime(snapshot.Uptime);

        if (snapshot.IsRunning)
        {
            StatusBadge.Background = RunningBadgeBackground;
            StatusText.Foreground = RunningBadgeForeground;
            StatusText.Text = I18nManager.Instance["Overlay.Monitor.Running"];
        }
        else
        {
            StatusBadge.Background = ExitedBadgeBackground;
            StatusText.Foreground = ExitedBadgeForeground;
            StatusText.Text = I18nManager.Instance["Overlay.Monitor.Exited"];
        }

        CpuValueText.Text = $"{snapshot.CpuPercent:0.0}%";
        CpuProgressBar.Value = snapshot.CpuPercent;

        MemoryValueText.Text = GameProcessMonitor.FormatBytes(snapshot.WorkingSetBytes);
        var privateText = GameProcessMonitor.FormatBytes(snapshot.PrivateMemoryBytes);
        var peakText = GameProcessMonitor.FormatBytes(snapshot.PeakWorkingSetBytes);
        MemoryDetailText.Text = string.Format(
            I18nManager.Instance["Overlay.Monitor.MemoryDetail"],
            privateText,
            peakText);

        var memBarPercent = snapshot.SystemTotalMemoryBytes > 0
            ? Math.Clamp((double)snapshot.WorkingSetBytes / snapshot.SystemTotalMemoryBytes * 100.0, 0.0, 100.0)
            : 0.0;
        MemoryProgressBar.Value = memBarPercent;

        if (snapshot.SystemTotalMemoryBytes > 0)
        {
            var sysUsed = snapshot.SystemTotalMemoryBytes - snapshot.SystemAvailableMemoryBytes;
            SysMemText.Text = $"{GameProcessMonitor.FormatBytes(sysUsed)} / {GameProcessMonitor.FormatBytes(snapshot.SystemTotalMemoryBytes)} ({snapshot.SystemMemoryPercent:0}%)";
        }
        else
        {
            SysMemText.Text = "--";
        }

        ThreadsText.Text = snapshot.IsRunning ? snapshot.ThreadCount.ToString() : "--";
        HandlesText.Text = snapshot.IsRunning ? snapshot.HandleCount.ToString() : "--";

        UpdateSparkline(CpuSparkline, CpuChartCanvas, snapshot.CpuHistory, fixedMax: 100.0);
        UpdateSparkline(MemorySparkline, MemoryChartCanvas, snapshot.MemoryMbHistory, fixedMax: null);
    }

    private static string FormatUptime(TimeSpan uptime)
    {
        if (uptime.TotalHours >= 1)
            return $"{(int)uptime.TotalHours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";

        return $"00:{uptime.Minutes:00}:{uptime.Seconds:00}";
    }

    private static void UpdateSparkline(
        Polyline polyline,
        Canvas canvas,
        IReadOnlyList<double> values,
        double? fixedMax)
    {
        var width = canvas.Bounds.Width;
        var height = canvas.Bounds.Height;
        if (width <= 2 || height <= 2 || values.Count == 0)
        {
            polyline.Points = Array.Empty<Point>();
            return;
        }

        var maxVal = fixedMax ?? 0.0;
        if (!fixedMax.HasValue)
        {
            foreach (var v in values)
                if (v > maxVal)
                    maxVal = v;
            maxVal = Math.Max(maxVal * 1.15, 1.0);
        }

        const double padY = 3.0;
        var usableHeight = Math.Max(height - padY * 2, 1.0);
        var points = new Points();

        if (values.Count == 1)
        {
            var ratio = Math.Clamp(values[0] / maxVal, 0.0, 1.0);
            var y = height - padY - ratio * usableHeight;
            points.Add(new Point(0, y));
            points.Add(new Point(width, y));
        }
        else
        {
            var stepX = width / (values.Count - 1);
            for (var i = 0; i < values.Count; i++)
            {
                var x = i * stepX;
                var ratio = Math.Clamp(values[i] / maxVal, 0.0, 1.0);
                var y = height - padY - ratio * usableHeight;
                points.Add(new Point(x, y));
            }
        }

        polyline.Points = points;
    }

    private void ShowActionFeedback(string message)
    {
        ActionFeedbackText.Text = message;
        ActionFeedbackText.IsVisible = true;
        _feedbackClearDeadline = DateTime.UtcNow.AddSeconds(3);
    }

    private void ResumeBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        _closeOverlay?.Invoke();
    }

    private void OpenFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var path = _versionConfig?.VersionPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch
        {
            // 忽略打开目录失败
        }
    }

    private void TrimMemoryBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (GameProcessMonitor.TryTrimWorkingSet(_targetProcess))
        {
            ShowActionFeedback(I18nManager.Instance["Overlay.Actions.TrimMemory.Done"]);
            RefreshMonitor();
        }
    }

    private void KillGameBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_targetProcess is null)
            return;

        var now = DateTime.UtcNow;
        if (!_killConfirmDeadline.HasValue || now >= _killConfirmDeadline.Value)
        {
            _killConfirmDeadline = now.AddSeconds(3);
            KillGameText.Text = I18nManager.Instance["Overlay.Actions.KillGame.Confirm"];
            return;
        }

        _killConfirmDeadline = null;
        KillGameText.Text = I18nManager.Instance["Overlay.Actions.KillGame"];

        try
        {
            if (!_targetProcess.HasExited)
                _targetProcess.Kill(entireProcessTree: true);
        }
        catch
        {
            // 进程可能已退出或无权限终止
        }
    }
}
