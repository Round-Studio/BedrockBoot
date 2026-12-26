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
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Wallpaper.Avalonia.Native;

namespace Wallpaper.Avalonia.Controls;

/// <summary>
/// 一个无边框桌面缩略图窗口，跟随指定的主窗口移动/缩放，
/// 始终保持在主窗口 Z 序下方，主窗口最小化时自动隐藏。
/// </summary>
[SupportedOSPlatform("windows")]
public partial class DesktopThumbnailWindow : Window
{
    // ──────────────────────────────────────────────
    //  内部状态
    // ──────────────────────────────────────────────
    private Window? _owner;
    private IntPtr _ownerHwnd = IntPtr.Zero;
    private IntPtr _myHwnd = IntPtr.Zero;
    private bool _isFollowing;
    private DispatcherTimer? _syncTimer;
    private bool _lastWasMinimized;

    // ──────────────────────────────────────────────
    //  构造
    // ──────────────────────────────────────────────
    public DesktopThumbnailWindow()
    {
        InitializeComponent();

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Console.WriteLine(@"当前仅支持 Windows。");
            return;
        }

        Opened += OnOpened;
        Closed += OnClosed;
    }

    // ──────────────────────────────────────────────
    //  公开方法：绑定到主窗口并显示
    // ──────────────────────────────────────────────
    /// <summary>
    /// 绑定到指定的主窗口，并将本窗口显示在主窗口下方。
    /// </summary>
    public void ShowBelow(Window owner)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        if (_isFollowing)
            DetachOwner();

        _owner = owner;
        AttachOwner();

        // 显示前先缓存 owner 句柄并同步矩形，避免以默认/0 尺寸创建渲染目标
        var handle = owner.TryGetPlatformHandle();
        if (handle != null)
            _ownerHwnd = handle.Handle;

        SyncPositionAndSize();
        Show();

        // 窗口显示后立即再校一次位置/大小同步和 Z 序设定
        Dispatcher.UIThread.Post(() =>
        {
            SyncPositionAndSize();
            EnsureZOrder();
        }, DispatcherPriority.Loaded);
    }

    // ──────────────────────────────────────────────
    //  事件绑定 / 解绑
    // ──────────────────────────────────────────────
    private void AttachOwner()
    {
        if (_owner == null) return;

        _owner.PositionChanged += OnOwnerPositionChanged;
        _owner.SizeChanged += OnOwnerSizeChanged;
        _owner.Activated += OnOwnerActivated;
        _owner.Deactivated += OnOwnerDeactivated;

        // 启动定时器，轮询窗口状态（最小化检测、位置/大小同步）
        StartSyncTimer();
        _isFollowing = true;
    }

    private void DetachOwner()
    {
        StopSyncTimer();

        if (_owner == null) return;

        _owner.PositionChanged -= OnOwnerPositionChanged;
        _owner.SizeChanged -= OnOwnerSizeChanged;
        _owner.Activated -= OnOwnerActivated;
        _owner.Deactivated -= OnOwnerDeactivated;
        _owner = null;
        _ownerHwnd = IntPtr.Zero;
        _isFollowing = false;
    }

    // ──────────────────────────────────────────────
    //  窗口生命周期
    // ──────────────────────────────────────────────
    private void OnOpened(object? sender, EventArgs e)
    {
        // 缓存自身 HWND
        var handle = TryGetPlatformHandle();
        if (handle != null)
            _myHwnd = handle.Handle;

        if (_myHwnd != IntPtr.Zero)
        {
            // 确保窗口不在任务栏显示
            RemoveFromTaskbar();

            // Win10 / Win11 自适应圆角
            WindowHelper.ApplySystemCornerPreference(_myHwnd);
        }

        // 让 Avalonia 内部缓存的窗口位置/尺寸与原生矩形对齐，
        // 防止 Avalonia 在后续状态变化时用旧缓存"反扑"重设窗口
        SyncManagedState();
    }

    /// <summary>
    /// 把原生矩形回写到 Avalonia 的 Window 状态，保持两侧一致。
    /// </summary>
    private void SyncManagedState()
    {
        if (_ownerHwnd == IntPtr.Zero || _myHwnd == IntPtr.Zero)
            return;

        if (!WindowHelper.GetWindowRect(_ownerHwnd, out var rect))
            return;

        try
        {
            Position = new PixelPoint(rect.Left, rect.Top);
            Width = rect.Width;
            Height = rect.Height;
        }
        catch
        {
            // 窗口尚未完全初始化时忽略，下一轮定时同步会再对齐
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        DetachOwner();
    }

    // ──────────────────────────────────────────────
    //  主窗口事件处理
    // ──────────────────────────────────────────────
    private void OnOwnerPositionChanged(object? sender, PixelPointEventArgs e)
    {
        SyncPositionAndSize();
        EnsureZOrder();
    }

    private void OnOwnerSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        SyncPositionAndSize();
        EnsureZOrder();
    }

    private void OnOwnerActivated(object? sender, EventArgs e)
    {
        // 主窗口获得焦点 → 立即复位 Z 序和位置
        Dispatcher.UIThread.Post(() =>
        {
            SyncPositionAndSize();
            EnsureZOrder();
        }, DispatcherPriority.Render);
    }

    private void OnOwnerDeactivated(object? sender, EventArgs e)
    {
        // 主窗口失去焦点（如弹出新窗口）→ 立即确保 Z 序正确
        Dispatcher.UIThread.Post(() =>
        {
            EnsureZOrder();
        }, DispatcherPriority.Render);
    }

    // ──────────────────────────────────────────────
    //  同步定时器（兜底）
    // ──────────────────────────────────────────────
    private void StartSyncTimer()
    {
        _syncTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(50),
            DispatcherPriority.Background,
            OnSyncTimerTick);
        _syncTimer.Start();
    }

    private void StopSyncTimer()
    {
        if (_syncTimer != null)
        {
            _syncTimer.Stop();
            _syncTimer = null;
        }
    }

    private void OnSyncTimerTick(object? sender, EventArgs e)
    {
        if (_owner == null || _myHwnd == IntPtr.Zero) return;

        // 缓存 owner HWND
        if (_ownerHwnd == IntPtr.Zero)
        {
            var handle = _owner.TryGetPlatformHandle();
            if (handle != null)
                _ownerHwnd = handle.Handle;
        }

        if (_ownerHwnd == IntPtr.Zero) return;

        // 检测主窗口是否最小化
        bool isMinimized = WindowHelper.IsIconic(_ownerHwnd);
        if (isMinimized != _lastWasMinimized)
        {
            _lastWasMinimized = isMinimized;
            if (isMinimized)
                HideThumbnail();
            else
            {
                ShowThumbnail();
                // 恢复后立即同步位置
                SyncPositionAndSize();
                EnsureZOrder();
            }
        }

        // 主窗口非最小化时持续同步（位置 + Z 序）
        if (!isMinimized)
        {
            SyncPositionAndSize();
            EnsureZOrder();
        }
    }

    // ──────────────────────────────────────────────
    //  核心逻辑
    // ──────────────────────────────────────────────
    /// <summary>
    /// 将本窗口移动/缩放至与主窗口一致。
    /// </summary>
    private void SyncPositionAndSize()
    {
        if (_owner == null || _myHwnd == IntPtr.Zero) return;

        // 缓存 owner HWND
        if (_ownerHwnd == IntPtr.Zero)
        {
            var handle = _owner.TryGetPlatformHandle();
            if (handle != null)
                _ownerHwnd = handle.Handle;
        }

        if (_ownerHwnd == IntPtr.Zero) return;

        // 获取主窗口的屏幕矩形
        if (!WindowHelper.GetWindowRect(_ownerHwnd, out var rect))
            return;

        int width = rect.Width;
        int height = rect.Height;

        if (width <= 0 || height <= 0) return;

        WindowHelper.MoveWindow(_myHwnd, rect.Left, rect.Top, width, height);
    }

    /// <summary>
    /// 确保本窗口 Z 序紧贴在主窗口正下方。
    /// </summary>
    private void EnsureZOrder()
    {
        if (_ownerHwnd == IntPtr.Zero || _myHwnd == IntPtr.Zero) return;
        WindowHelper.PlaceBelow(_myHwnd, _ownerHwnd);
    }

    // ──────────────────────────────────────────────
    //  显隐控制
    // ──────────────────────────────────────────────
    private void HideThumbnail()
    {
        if (_myHwnd != IntPtr.Zero)
            WindowHelper.ShowWindow(_myHwnd, WindowHelper.SW_HIDE);
    }

    private void ShowThumbnail()
    {
        if (_myHwnd != IntPtr.Zero)
        {
            WindowHelper.ShowWindow(_myHwnd, WindowHelper.SW_SHOWNOACTIVATE);
            // 显示后恢复 Z 序
            EnsureZOrder();
        }
    }

    // ──────────────────────────────────────────────
    //  从任务栏移除
    // ──────────────────────────────────────────────
    private void RemoveFromTaskbar()
    {
        if (_myHwnd == IntPtr.Zero) return;

        IntPtr exStyle = WindowHelper.GetWindowLongPtrW(_myHwnd, WindowHelper.GWL_EXSTYLE);
        long exStyleVal = exStyle.ToInt64();

        // 添加 WS_EX_TOOLWINDOW（不在任务栏显示）
        // 添加 WS_EX_NOACTIVATE（禁止被激活，防止跳到主窗口上方）
        // 移除 WS_EX_APPWINDOW
        exStyleVal |= WindowHelper.WS_EX_TOOLWINDOW;
        exStyleVal |= WindowHelper.WS_EX_NOACTIVATE;
        exStyleVal &= ~WindowHelper.WS_EX_APPWINDOW;

        _ = WindowHelper.SetWindowLongPtrW(_myHwnd, WindowHelper.GWL_EXSTYLE, new IntPtr(exStyleVal));
    }
}
