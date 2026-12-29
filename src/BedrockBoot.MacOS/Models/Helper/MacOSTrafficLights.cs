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
using System.Runtime.InteropServices;

namespace BedrockBoot.MacOS.Models.Helper;

/// <summary>
/// macOS 红绿灯辅助。按钮始终留在原生标题栏容器内——AppKit 只在那里维护
/// 红绿灯的点击跟踪，搬进 contentView 后视觉位置会变但点不动。
/// 做法：setTitlebarAppearsTransparent 隐藏底色，再把 NSTitlebarContainerView
/// 与 NSTitlebarView 一起撑高（顶边不动、向下伸展），红绿灯在容器内垂直居中，
/// 既与自绘页头同行又保持原生可点击。
/// AppKit 在窗口布局时会重置容器高度，本方法幂等，可在每次布局后重复调用。
/// </summary>
public static class MacOSTrafficLights
{
    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";

    // NSWindowButton: close / miniaturize / zoom
    private const long CloseButton = 0;
    private const long MiniaturizeButton = 1;
    private const long ZoomButton = 2;

    // NSTitlebarSeparatorStyle: Automatic / None
    private const nuint SeparatorAutomatic = 0;
    private const nuint SeparatorNone = 1;

    // 标准标题栏高度 28，红绿灯默认居中在 14pt
    private const double StandardTitleBarHeight = 28;
    private const double StandardCenterY = 14;

    [DllImport(ObjCLib, EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport(ObjCLib, EntryPoint = "sel_registerName")]
    private static extern IntPtr SelRegisterName(string name);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr_Byte(IntPtr receiver, IntPtr selector, byte value);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr_Nuint(IntPtr receiver, IntPtr selector, nuint value);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr_Point(IntPtr receiver, IntPtr selector, NSPoint point);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr_Rect(IntPtr receiver, IntPtr selector, NSRect rect);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendRect(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend_stret")]
    private static extern void SendStret_Rect(out NSRect rect, IntPtr receiver, IntPtr selector);

    private static NSRect GetFrame(IntPtr view)
    {
        var selector = SelRegisterName("frame");
        // arm64 通过 objc_msgSend 直接返回 NSRect，不提供 x86_64 所需的 objc_msgSend_stret。
        if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
            return SendRect(view, selector);

        SendStret_Rect(out var frame, view, selector);
        return frame;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSPoint
    {
        public double X;
        public double Y;

        public NSPoint(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect
    {
        public double X;
        public double Y;
        public double Width;
        public double Height;

        public NSRect(double x, double y, double width, double height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }

    // 首次移动前记录按钮原始 x，供 Restore 还原（纵向随容器撑高恢复，无需记录 y）
    private static double[]? _originalX;

    /// <summary>
    /// 隐藏标题栏底色并把标题栏容器撑高，使原生红绿灯垂直居中于 centerY、
    /// close 按钮原点横向落在 originX（相邻按钮间距 spacing）。幂等。
    /// </summary>
    public static void Apply(IntPtr windowHandle, double centerY, double originX, double spacing = 20)
    {
        var window = ResolveWindow(windowHandle);
        if (window == IntPtr.Zero) return;

        SendVoid_Ptr_Byte(window, SelRegisterName("setTitlebarAppearsTransparent:"), 1);
        SendVoid_Ptr_Nuint(window, SelRegisterName("setTitlebarSeparatorStyle:"), SeparatorNone);

        var close = FindButton(window, CloseButton);
        if (close == IntPtr.Zero) return;

        // close -> NSTitlebarView -> NSTitlebarContainerView
        var titlebarView = SendPtr(close, SelRegisterName("superview"));
        var container = SendPtr(titlebarView, SelRegisterName("superview"));
        if (titlebarView == IntPtr.Zero || container == IntPtr.Zero) return;

        var targetHeight = centerY * 2;

        var cf = GetFrame(container);
        if (cf.Height != targetHeight)
        {
            // 顶边不动、向下伸展到内容区上方
            SendVoid_Ptr_Rect(container, SelRegisterName("setFrame:"),
                new NSRect(cf.X, cf.Y + cf.Height - targetHeight, cf.Width, targetHeight));
            Console.WriteLine($@"[MacOSTrafficLights] 标题栏容器 {cf.Height:0}→{targetHeight:0}（红绿灯中心 {centerY:0}pt）");
        }

        // 容器和宿主视图都不裁剪，避免按钮/拖拽区被 28pt 原高度截断
        SendVoid_Ptr_Byte(container, SelRegisterName("setClipsToBounds:"), 0);
        SendVoid_Ptr_Byte(titlebarView, SelRegisterName("setClipsToBounds:"), 0);

        var tf = GetFrame(titlebarView);
        if (tf.Height != targetHeight)
            SendVoid_Ptr_Rect(titlebarView, SelRegisterName("setFrame:"),
                new NSRect(tf.X, tf.Y, tf.Width, targetHeight));

        // 三个按钮在 titlebarView 内垂直居中到 centerY、横向从 originX 起排开
        // （AppKit 坐标原点在左下；原始 x 在首次移动前记录，供 Restore 还原）
        var buttonY = targetHeight - centerY - 8;
        var types = new[] { CloseButton, MiniaturizeButton, ZoomButton };
        if (_originalX == null)
        {
            _originalX = new double[types.Length];
            for (var i = 0; i < types.Length; i++)
            {
                var button = FindButton(window, types[i]);
                if (button == IntPtr.Zero) continue;

                _originalX[i] = GetFrame(button).X;
            }
        }

        for (var i = 0; i < types.Length; i++)
        {
            var button = FindButton(window, types[i]);
            if (button == IntPtr.Zero) continue;

            var bf = GetFrame(button);
            var targetX = originX + i * spacing;
            if (bf.Y != buttonY || bf.X != targetX)
                SendVoid_Ptr_Point(button, SelRegisterName("setFrameOrigin:"), new NSPoint(targetX, buttonY));
        }
    }

    /// <summary>恢复系统默认标题栏外观与高度（切回系统标题栏时调用）。</summary>
    public static void Restore(IntPtr windowHandle)
    {
        var window = ResolveWindow(windowHandle);
        if (window == IntPtr.Zero) return;

        SendVoid_Ptr_Byte(window, SelRegisterName("setTitlebarAppearsTransparent:"), 0);
        SendVoid_Ptr_Nuint(window, SelRegisterName("setTitlebarSeparatorStyle:"), SeparatorAutomatic);

        var close = FindButton(window, CloseButton);
        if (close == IntPtr.Zero) return;

        var titlebarView = SendPtr(close, SelRegisterName("superview"));
        var container = SendPtr(titlebarView, SelRegisterName("superview"));
        if (titlebarView == IntPtr.Zero || container == IntPtr.Zero) return;

        var cf = GetFrame(container);
        if (cf.Height != StandardTitleBarHeight)
            SendVoid_Ptr_Rect(container, SelRegisterName("setFrame:"),
                new NSRect(cf.X, cf.Y + cf.Height - StandardTitleBarHeight, cf.Width, StandardTitleBarHeight));

        var tf = GetFrame(titlebarView);
        if (tf.Height != StandardTitleBarHeight)
            SendVoid_Ptr_Rect(titlebarView, SelRegisterName("setFrame:"),
                new NSRect(tf.X, tf.Y, tf.Width, StandardTitleBarHeight));

        var types = new[] { CloseButton, MiniaturizeButton, ZoomButton };
        var buttonY = StandardTitleBarHeight - StandardCenterY - 8;
        for (var i = 0; i < types.Length; i++)
        {
            var button = FindButton(window, types[i]);
            if (button == IntPtr.Zero) continue;

            var bf = GetFrame(button);
            var x = _originalX?[i] ?? bf.X;
            SendVoid_Ptr_Point(button, SelRegisterName("setFrameOrigin:"), new NSPoint(x, buttonY));
        }
    }

    private static IntPtr ResolveWindow(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero) return IntPtr.Zero;

        var selResponds = SelRegisterName("respondsToSelector:");
        var selStandardButton = SelRegisterName("standardWindowButton:");

        if (SendPtr_Ptr(windowHandle, selResponds, selStandardButton) != IntPtr.Zero)
            return windowHandle;

        // 句柄可能是 NSView，取其所属 NSWindow
        var selWindow = SelRegisterName("window");
        if (SendPtr_Ptr(windowHandle, selResponds, selWindow) == IntPtr.Zero)
            return IntPtr.Zero;

        return SendPtr(windowHandle, selWindow);
    }

    private static IntPtr FindButton(IntPtr window, long buttonType) =>
        SendPtr_Ptr(window, SelRegisterName("standardWindowButton:"), (IntPtr)buttonType);
}
