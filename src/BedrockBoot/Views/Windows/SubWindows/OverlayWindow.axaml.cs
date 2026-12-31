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
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Game;
using Microsoft.Win32.SafeHandles;

namespace BedrockBoot.Views.Windows.SubWindows;

public partial class OverlayWindow : Window
{
    // --- Win32 常量 ---
    private const int GWL_EXSTYLE = -20;
    private const int GWL_STYLE = -16;
    private const int WS_CHILD = 0x40000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SWP_NOMOVE = 0x0002;
    private const int SWP_NOSIZE = 0x0001;
    private const int SWP_NOZORDER = 0x0004;
    private const int SWP_NOACTIVATE = 0x0010;
    private const int HWND_TOP = 0;

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_SHIFT = 0x10;
    private const int VK_TAB = 0x09;
    private const int VK_ESCAPE = 0x1B;
    private readonly string _expectedVersion = string.Empty;

    // --- 成员变量 ---
    private readonly LowLevelKeyboardProc _proc;

    // 目标进程信息
    private readonly Process? _targetProcess;
    private IntPtr _hookID = IntPtr.Zero;

    // 动画控制
    private volatile bool _isAnimating;
    private bool _isEmbedded;
    private bool _isOverlayVisible;

    // UWP特定变量
    private bool _isUWPApp;
    private RECT _lastAppliedRect;
    private IntPtr _myHandle = IntPtr.Zero;
    private bool _nextAction;
    private volatile bool _pendingAction;
    private DispatcherTimer? _syncTimer;
    private IntPtr _targetHwnd = IntPtr.Zero;
    private readonly int _targetPid;
    private volatile bool _closed;

    public OverlayWindow(Process targetProcess, string expectedVersion, VersionConfig? versionConfig = null)
    {
#if LINUX || OSX
        Console.WriteLine("Linux 无法开启窗口覆盖");
        return;
#endif
        InitializeComponent();

        // 保存目标进程和期望版本
        _targetProcess = targetProcess;
        _targetPid = targetProcess.Id;
        _expectedVersion = expectedVersion;

        VersionBox.Text = $"Game Overlay (Ver.{GlobalModel.BodyVersion})";
        OverlayMainView.AttachContext(targetProcess, expectedVersion, versionConfig, () => SetOverlayState(false));

        try
        {
            targetProcess.EnableRaisingEvents = true;
            targetProcess.Exited += OnTargetProcessExited;
        }
        catch
        {
            // 进程可能已退出或无权限监听退出事件
        }

        _proc = HookCallback;

        // 确保窗口在最上层
        Topmost = true;

        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    // 只申请同步权限，不创建或修改游戏端的手动复位事件。旧版未创建或无权限时不抛异常。
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeWaitHandle OpenEventW(uint desiredAccess, bool inheritHandle, string name);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

    internal static bool IsGameOverlayReady(int pid)
    {
        const uint SYNCHRONIZE = 0x00100000;
        const uint WAIT_OBJECT_0 = 0;
        using var ready = OpenEventW(SYNCHRONIZE, false, $@"Local\BedrockBoot.GameOverlay.Ready.{pid}");
        return !ready.IsInvalid && WaitForSingleObject(ready, 0) == WAIT_OBJECT_0;
    }

    private bool ShouldYieldToGameOverlay()
    {
        if (_closed) return true;
        if (!IsGameOverlayReady(_targetPid)) return false;

        // 窗口查找和快捷键回调都不等待 UI 线程清理。
        _closed = true;
        Dispatcher.UIThread.Post(Close);
        return true;
    }

    // --- Win32 API 导入 ---
    [DllImport("user32.dll")]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, ref RECT rectangle);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

    // 枚举窗口相关API
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder strText, int maxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, ref RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy,
        uint uFlags);

    // 键盘钩子相关
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private void OnWindowOpened(object? sender, EventArgs e)
    {
#if LINUX || OSX
        Console.WriteLine("Linux 无法开启窗口覆盖");
        return;
#endif
        var platformHandle = TryGetPlatformHandle();
        if (platformHandle == null) return;
        _myHandle = platformHandle.Handle;

        // 初始化窗口状态 - 完全隐藏且不嵌入
        InitializeHiddenState();

        // 异步查找目标窗口，因为进程启动后窗口可能需要时间创建
        Task.Run(async () =>
        {
            // 最多重试20次，每次间隔1000毫秒
            for (var i = 0; i < 20; i++)
            {
                try
                {
                    if (ShouldYieldToGameOverlay()) return;
                    var foundHwnd = FindTargetWindow();

                    if (foundHwnd != IntPtr.Zero)
                    {
                        // 在UI线程中更新目标窗口句柄
                        Dispatcher.UIThread.Invoke(() =>
                        {
                            if (ShouldYieldToGameOverlay()) return;
                            _targetHwnd = foundHwnd;

                            // 检查是否是UWP应用
                            _isUWPApp = IsUWPWindow(foundHwnd);

                            // 现在找到了目标窗口，可以继续初始化
                            InitializeOverlay();
                        });
                        break;
                    }
                }
                catch (Exception exception)
                {
                    Console.WriteLine(exception);
                }

                await Task.Delay(1000);
            }

            // 如果最终还是找不到窗口，则显示错误提示或禁用功能
            if (_targetHwnd == IntPtr.Zero)
                Dispatcher.UIThread.Invoke(() =>
                {
                    Console.WriteLine($@"无法找到目标进程的窗口");
                });
        });
    }

    private IntPtr FindTargetWindow()
    {
        if (_targetProcess == null) return IntPtr.Zero;
    
        IntPtr foundHandle = IntPtr.Zero;
    
        EnumWindows((hWnd, lParam) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
        
            StringBuilder sbClass = new StringBuilder(256);
            GetClassName(hWnd, sbClass, 256);
            string className = sbClass.ToString();
        
            if (className.Contains("ConsoleWindowClass") || className.Contains("Ghost")) 
                return true;
        
            GetWindowThreadProcessId(hWnd, out uint pid);
        
            if (pid == _targetPid)
            {
                foundHandle = hWnd;
                return false;
            }
        
            if (className == "ApplicationFrameWindow")
            {
                bool isMatch = false;
                EnumChildWindows(hWnd, (childHwnd, l) =>
                {
                    GetWindowThreadProcessId(childHwnd, out uint childPid);
                    if (childPid == _targetPid)
                    {
                        isMatch = true;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            
                if (isMatch)
                {
                    foundHandle = hWnd;
                    return false;
                }
            }
        
            return true;
        }, IntPtr.Zero);
    
        return foundHandle;
    }

    private void InitializeHiddenState()
    {
        // 确保窗口初始状态是隐藏的且没有嵌入关系
        _isOverlayVisible = false;
        _isEmbedded = false;

        // 设置窗口样式 - 透明且不可激活，不影响底层窗口
        var exStyle = GetWindowLong(_myHandle, GWL_EXSTYLE);
        exStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLong(_myHandle, GWL_EXSTYLE, exStyle);

        // 完全隐藏窗口直到需要显示
        ShowWindow(_myHandle, SW_HIDE);
        EnableWindow(_myHandle, false);

        // 在Avalonia层面也设置为不可点击
        IsHitTestVisible = false;
        OverlayRoot.IsHitTestVisible = false;
    }

    private bool IsUWPWindow(IntPtr hwnd)
    {
        var className = GetClassName(hwnd);
        var windowText = GetWindowText(hwnd);

        // 检查窗口类名是否是UWP相关
        if (className.Contains("ApplicationFrame") ||
            className.Contains("Windows.UI.Core") ||
            className.Contains("Windows.UI.Xaml"))
            return true;

        // 检查是否是通过ApplicationFrameHost承载的UWP应用
        GetWindowThreadProcessId(hwnd, out var pid);
        var process = Process.GetProcessById((int)pid);
        if (process.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    private string GetClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        var length = GetClassName(hWnd, sb, sb.Capacity);

        // 检查API调用是否成功
        if (length == 0)
        {
            // 获取最后的错误代码
            var errorCode = Marshal.GetLastWin32Error();
            if (errorCode != 0)
            {
                Console.WriteLine($@"GetClassName failed with error code: {errorCode}");
                return string.Empty;
            }
        }

        return sb.ToString(0, Math.Min(length, 255));
    }

    private string GetWindowText(IntPtr hWnd)
    {
        var length = GetWindowTextLength(hWnd);
        if (length == 0) return "";

        var sb = new StringBuilder(length + 1);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private void InitializeOverlay()
    {
        // 3. 挂载全局键盘钩子
        using (var curProcess = Process.GetCurrentProcess())
        using (var curModule = curProcess.MainModule)
        {
            _hookID = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(curModule?.ModuleName), 0);
        }

        // 4. 启动同步计时器 (30 FPS 左右)
        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(32) };
        _syncTimer.Tick += (s, ev) => SyncSize();
        _syncTimer.Start();

        // 确保初始状态为隐藏（已在InitializeHiddenState中设置）
        SetOverlayState(false);
    }

    private void SetOverlayState(bool visible)
    {
        if (_closed || (visible && ShouldYieldToGameOverlay())) return;

        // 如果当前正在动画中，记录下一个动作，稍后执行
        if (_isAnimating)
        {
            _pendingAction = true;
            _nextAction = visible;
            return;
        }

        // 如果状态相同，无需操作
        if (_isOverlayVisible == visible) return;

        // 开始动画
        StartAnimation(visible);
    }

    private async void StartAnimation(bool visible)
    {
        _isAnimating = true;

        if (visible)
        {
            // 显示操作：直接显示，然后执行淡入动画
            ShowOverlayImmediate();
            // 执行淡入动画
            await AnimateOpacity(0, 1, 100); // 100ms淡入
        }
        else
        {
            // 隐藏操作：先执行淡出动画，然后隐藏
            await AnimateOpacity(1, 0, 150); // 150ms淡出
            if (_closed) return;
            HideOverlayInternal();
        }

        _isAnimating = false;

        // 检查是否有待处理的动作
        if (_pendingAction)
        {
            _pendingAction = false;
            // 递归调用，执行待处理的动作
            SetOverlayState(_nextAction);
        }
    }

    private async Task AnimateOpacity(double startOpacity, double endOpacity, int durationMs)
    {
        const int steps = 10;
        var stepDuration = durationMs / steps;
        var stepValue = (endOpacity - startOpacity) / steps;

        OverlayRoot.Opacity = startOpacity;

        for (var i = 1; i <= steps; i++)
        {
            // 检查是否在动画过程中被中断
            if (_closed || !_isAnimating) return;

            var newOpacity = startOpacity + stepValue * i;
            if (newOpacity < 0) newOpacity = 0;
            if (newOpacity > 1) newOpacity = 1;

            OverlayRoot.Opacity = newOpacity;
            await Task.Delay(stepDuration);
        }

        OverlayRoot.Opacity = endOpacity;
    }

    private void ShowOverlayImmediate()
    {
        _isOverlayVisible = true;

        if (_targetHwnd == IntPtr.Zero) return;

        // 统一使用非子窗口的顶层叠层模式，避免 WS_CHILD 与 DirectX 交换链冲突导致闪烁
        // ⚠️不要给本窗口手工加 WS_EX_LAYERED：Avalonia 走 DirectComposition(NOREDIRECTIONBITMAP)
        // 渲染，分层窗口未经 SetLayeredWindowAttributes 初始化前会被合成器完全拒绝绘制（窗口隐形）
        _isEmbedded = true;

        var exStyle = GetWindowLong(_myHandle, GWL_EXSTYLE);
        exStyle &= ~WS_EX_TRANSPARENT;
        exStyle &= ~WS_EX_NOACTIVATE;
        exStyle &= ~WS_EX_LAYERED;
        exStyle |= WS_EX_TOOLWINDOW;
        SetWindowLong(_myHandle, GWL_EXSTYLE, exStyle);

        if (GetTargetClientScreenRect(_targetHwnd, out var rect))
            ApplyOverlayBounds(rect, force: true);

        // 显示窗口
        ShowWindow(_myHandle, SW_SHOW);
        EnableWindow(_myHandle, true);

        // 在Avalonia层面允许点击
        IsHitTestVisible = true;
        OverlayRoot.IsHitTestVisible = true;

        // 激活并置顶焦点
        SetForegroundWindow(_myHandle);
        SetFocus(_myHandle);
    }

    private void HideOverlayInternal()
    {
        _isOverlayVisible = false;
        _isEmbedded = false;
        _lastAppliedRect = default;

        // 在Avalonia层面也设置为不可点击
        IsHitTestVisible = false;
        OverlayRoot.IsHitTestVisible = false;

        // 设置完全透明（虽然动画已经完成了淡出）
        OverlayRoot.Opacity = 0;

        // 设置窗口穿透样式以确保不影响目标窗口的鼠标事件
        var exStyle = GetWindowLong(_myHandle, GWL_EXSTYLE);
        exStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        exStyle &= ~WS_EX_LAYERED;
        SetWindowLong(_myHandle, GWL_EXSTYLE, exStyle);

        // 焦点彻底交还给游戏
        if (_targetHwnd != IntPtr.Zero)
        {
            SetForegroundWindow(_targetHwnd);
            SetFocus(_targetHwnd);
        }

        // 完全隐藏窗口
        ShowWindow(_myHandle, SW_HIDE);
        EnableWindow(_myHandle, false);
    }

    private void SyncSize()
    {
        // 只有在显示状态下且已同步绑定目标窗口时才校准位置和大小
        if (!_isOverlayVisible || !_isEmbedded || _targetHwnd == IntPtr.Zero || _myHandle == IntPtr.Zero) return;

        if (GetTargetClientScreenRect(_targetHwnd, out var rect))
            ApplyOverlayBounds(rect, force: false);
    }

    private bool GetTargetClientScreenRect(IntPtr hwnd, out RECT rect)
    {
        rect = default;
        if (!_isUWPApp)
        {
            var clientRect = new RECT();
            if (GetClientRect(hwnd, ref clientRect))
            {
                var width = clientRect.Right - clientRect.Left;
                var height = clientRect.Bottom - clientRect.Top;
                if (width > 0 && height > 0)
                {
                    var topLeft = new POINT { X = 0, Y = 0 };
                    if (ClientToScreen(hwnd, ref topLeft))
                    {
                        rect = new RECT
                        {
                            Left = topLeft.X,
                            Top = topLeft.Y,
                            Right = topLeft.X + width,
                            Bottom = topLeft.Y + height
                        };
                        return true;
                    }
                }
            }
        }

        return GetWindowRect(hwnd, ref rect);
    }

    private void ApplyOverlayBounds(RECT screenRect, bool force)
    {
        var w = screenRect.Right - screenRect.Left;
        var h = screenRect.Bottom - screenRect.Top;
        if (w <= 0 || h <= 0) return;

        if (!force &&
            screenRect.Left == _lastAppliedRect.Left &&
            screenRect.Top == _lastAppliedRect.Top &&
            screenRect.Right == _lastAppliedRect.Right &&
            screenRect.Bottom == _lastAppliedRect.Bottom)
        {
            return;
        }

        _lastAppliedRect = screenRect;

        var scaling = RenderScaling > 0 ? RenderScaling : 1.0;
        Width = w / scaling;
        Height = h / scaling;

        SetWindowPos(_myHandle, HWND_TOP,
            screenRect.Left, screenRect.Top,
            w, h,
            SWP_NOACTIVATE);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (!_closed && nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
        {
            var vkCode = Marshal.ReadInt32(lParam);

            // 检测 Shift + Tab (Toggle显示/隐藏)
            var isShiftDown = (GetKeyState(VK_SHIFT) & 0x8000) != 0;

            if (vkCode == VK_TAB && isShiftDown)
            {
                var foreground = GetForegroundWindow();
                // 仅当游戏窗口或叠层窗口在前端时响应
                if ((foreground == _targetHwnd || foreground == _myHandle) && !ShouldYieldToGameOverlay())
                {
                    // 异步切换 UI 状态，避免阻塞钩子链
                    Dispatcher.UIThread.Post(() => SetOverlayState(!_isOverlayVisible));

                    // 返回 1 吞掉按键，防止游戏内弹出多余菜单
                    return 1;
                }
            }

            // 检测 ESC (仅用于退出显示状态，不触发显示)
            if (vkCode == VK_ESCAPE)
            {
                var foreground = GetForegroundWindow();
                // 仅当叠层窗口在前端时响应ESC
                if (foreground == _myHandle && _isOverlayVisible && !ShouldYieldToGameOverlay())
                {
                    // 异步隐藏叠层，避免阻塞钩子链
                    Dispatcher.UIThread.Post(() => SetOverlayState(false));

                    // 返回 1 吞掉按键，防止游戏响应ESC
                    return 1;
                }
            }
        }

        return CallNextHookEx(_hookID, nCode, wParam, lParam);
    }

    private void OnTargetProcessExited(object? sender, EventArgs e)
    {
        _closed = true;
        Dispatcher.UIThread.Post(Close);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _syncTimer?.Stop();
        if (_hookID != IntPtr.Zero) UnhookWindowsHookEx(_hookID);
        if (_targetProcess != null) _targetProcess.Exited -= OnTargetProcessExited;
        OverlayMainView.Detach();
    }

    private void CloseBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        SetOverlayState(false);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
}