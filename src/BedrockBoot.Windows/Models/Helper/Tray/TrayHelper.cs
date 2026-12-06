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
using System.Runtime.InteropServices;
using BedrockBoot.Standard.Interface.Platform;

namespace BedrockBoot.Windows.Models.Helper.Tray;

public class TrayHelper : ITrayService
{
    private const string OwnerClassName = "BedrockBootTrayOwner";
    private const string ToolTip = "BedrockBoot";

    private const uint NIM_ADD = 0x0;
    private const uint NIM_MODIFY = 0x1;
    private const uint NIF_MESSAGE = 0x1;
    private const uint NIF_ICON = 0x2;
    private const uint NIF_TIP = 0x4;
    private const uint NIF_INFO = 0x10;
    private const uint NIIF_INFO = 0x1;
    private const uint IMAGE_ICON = 1;
    private const int SM_CXSMICON = 49;
    private const int SM_CYSMICON = 50;

    // 托盘回调消息（WM_APP 区段，避免与其他消息冲突）
    private const uint WM_TRAY_CALLBACK = 0x8000; // WM_APP
    // 菜单命令消息区间基址
    private const uint WM_COMMAND_MENU_BASE = 0x8100;

    private const uint WM_COMMAND = 0x0111;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;

    private const uint TPM_RIGHTBUTTON = 0x2;
    private const uint TPM_RIGHTALIGN = 0x8;
    private const uint TPM_BOTTOMALIGN = 0x20;

    private const uint MF_SEPARATOR = 0x800;

    private const string PersonalizeKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // uxtheme 序号导出（Win10 1903+）：让 TrackPopupMenu 原生按深/浅色渲染
    private const int PreferredAppMode_ForceLight = 3;
    private const int PreferredAppMode_ForceDark = 2;

    private static readonly object Sync = new();
    private static readonly WndProcDelegate WndProcKeepAlive = WndProc;
    private static IntPtr _ownerWindow;
    private static IntPtr _iconHandle;
    private static bool _initialized;
    private static bool _added;
    private static IReadOnlyList<TrayMenuItem> _menuItems = Array.Empty<TrayMenuItem>();

    public void Initialize()
    {
        lock (Sync)
        {
            if (_initialized) return;
            _initialized = true;

            _ownerWindow = CreateOwnerWindow();
            if (_ownerWindow == IntPtr.Zero)
            {
                Console.WriteLine(@"创建托盘图标失败：无法创建承载窗口");
                return;
            }

            _iconHandle = LoadTrayIcon();
            if (_iconHandle == IntPtr.Zero) Console.WriteLine(@"托盘图标为空图标");

            var data = CreateData();
            data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            data.uCallbackMessage = WM_TRAY_CALLBACK;
            data.szTip = ToolTip;

            _added = Shell_NotifyIcon(NIM_ADD, ref data);
            if (_added)
                Console.WriteLine(@"托盘图标已创建");
            else
                Console.WriteLine(@"创建托盘图标失败");
        }
    }

    public void SetMenuItems(IReadOnlyList<TrayMenuItem> items)
    {
        lock (Sync)
        {
            _menuItems = items ?? Array.Empty<TrayMenuItem>();
        }
    }

    public void ShowNotification(string title, string message)
    {
        lock (Sync)
        {
            if (!_added)
            {
                Console.WriteLine(@"托盘图标尚未创建，无法显示通知");
                return;
            }

            var data = CreateData();
            data.uFlags = NIF_INFO;
            data.szInfoTitle = Limit(title, 63);
            data.szInfo = Limit(message, 255);
            data.dwInfoFlags = NIIF_INFO;

            if (!Shell_NotifyIcon(NIM_MODIFY, ref data))
                Console.WriteLine(@"显示托盘通知失败");
            else
                Console.WriteLine(@"已通过托盘显示通知");
        }
    }

    private static void HandleTrayCallback(IntPtr lParam)
    {
        var message = (uint)(lParam.ToInt64() & 0xFFFFFFFF);

        // 左键双击 / 右键抬起都打开菜单；如需左键直接恢复窗口再拆分
        if (message != WM_RBUTTONUP && message != WM_LBUTTONDBLCLK && message != WM_CONTEXTMENU) return;

        IReadOnlyList<TrayMenuItem> items;
        lock (Sync)
        {
            items = _menuItems;
        }

        if (items.Count == 0) return;

        ShowContextMenu(items);
    }

    private static void ShowContextMenu(IReadOnlyList<TrayMenuItem> items)
    {
        // TrackPopupMenuEx 要求承载窗口为前台窗口，否则菜单外的点击无法关闭菜单
        if (!SetForegroundWindow(_ownerWindow))
            Console.WriteLine(@"托盘菜单：设置前台窗口失败");

        // 菜单主题按线程生效，须与 TrackPopupMenuEx 同线程、在菜单窗口创建前声明
        ApplySystemMenuTheme();

        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            Console.WriteLine(@"托盘菜单：创建菜单失败");
            return;
        }

        try
        {
            // 分割线不占用命令 ID 区间，可点击项按自身序号编址
            uint commandIndex = 0;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.IsSeparator)
                {
                    if (!AppendMenu(menu, MF_SEPARATOR, 0, null))
                        Console.WriteLine(@"托盘菜单：追加分割线失败");
                    continue;
                }

                if (!AppendMenu(menu, 0, WM_COMMAND_MENU_BASE + commandIndex, item.Text))
                    Console.WriteLine($@"托盘菜单：追加菜单项失败（{item.Text}）");
                commandIndex++;
            }

            if (!GetCursorPos(out var point)) point = default;

            // 阻塞至菜单关闭，随后的 WM_COMMAND 在同一线程派发
            if (!TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RIGHTALIGN | TPM_BOTTOMALIGN,
                    point.X, point.Y, _ownerWindow, IntPtr.Zero))
                Console.WriteLine(@"托盘菜单：弹出菜单失败");
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    /// <summary>按系统深浅色声明菜单渲染模式（uxtheme 未公开 API，低版本系统缺失时静默回退浅色）。</summary>
    private static void ApplySystemMenuTheme()
    {
        var dark = IsSystemDarkMode();
        try
        {
            SetPreferredAppMode(dark ? PreferredAppMode_ForceDark : PreferredAppMode_ForceLight);
            FlushMenuThemes();
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"设置菜单深浅色失败（系统过旧或 API 缺失），回退默认浅色：{ex.Message}");
        }
    }

    /// <summary>读取系统个性化设置判断深浅色模式（AppsUseLightTheme：1=浅色 0=深色）。</summary>
    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            if (key?.GetValue("AppsUseLightTheme") is int value) return value == 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取系统主题失败，菜单回退浅色：{ex.Message}");
        }
        return false;
    }

    private static void HandleMenuCommand(IntPtr wParam)
    {
        var commandId = (uint)(wParam.ToInt64() & 0xFFFF);

        IReadOnlyList<TrayMenuItem> items;
        lock (Sync)
        {
            items = _menuItems;
        }

        // 命令 ID 按可点击项顺序编址（分割线不占用），须跳过分割线反查
        var index = (int)(commandId - WM_COMMAND_MENU_BASE);
        if (index < 0) return;

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].IsSeparator) continue;
            if (index-- != 0) continue;

            try
            {
                items[i].OnClick?.Invoke();
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"托盘菜单项执行失败：{ex}");
            }
            return;
        }
    }

    private static string Limit(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static NOTIFYICONDATAW CreateData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _ownerWindow,
        uID = 0,
        hIcon = _iconHandle,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private static IntPtr CreateOwnerWindow()
    {
        var moduleHandle = GetModuleHandle(null);

        var windowClass = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProcKeepAlive),
            hInstance = moduleHandle,
            lpszClassName = OwnerClassName
        };

        if (RegisterClassEx(ref windowClass) == 0)
            Console.WriteLine(@"注册托盘承载窗口类失败");

        return CreateWindowEx(0, OwnerClassName, OwnerClassName, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero,
            moduleHandle, IntPtr.Zero);
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_TRAY_CALLBACK:
                HandleTrayCallback(lParam);
                return IntPtr.Zero;
            case WM_COMMAND:
                HandleMenuCommand(wParam);
                return IntPtr.Zero;
            default:
                return DefWindowProc(hWnd, msg, wParam, lParam);
        }
    }

    private static IntPtr LoadTrayIcon()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            Console.WriteLine(@"无法获取进程路径，托盘图标将使用系统默认图标");
            return IntPtr.Zero;
        }

        var icons = new IntPtr[1];
        if (ExtractIconEx(exePath, 0, null, icons, 1) > 0 && icons[0] != IntPtr.Zero)
            return icons[0];

        var handle = LoadImage(IntPtr.Zero, exePath, IMAGE_ICON, GetSystemMetrics(SM_CXSMICON),
            GetSystemMetrics(SM_CYSMICON), 0);
        if (handle == IntPtr.Zero) Console.WriteLine($@"加载托盘图标失败：{exePath}");
        return handle;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszMenuName;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszClassName;

        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr hinst, string lpszName, uint uType, int cxDesired,
        int cyDesired, uint fuLoad);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge,
        IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd,
        IntPtr lptpm);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    // uxtheme 未公开 API：按序号导入，Win10 1903 (18362) 起存在
    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern void SetPreferredAppMode(int preferredAppMode);

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();
}
