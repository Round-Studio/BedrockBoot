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

namespace BedrockBoot.Models.Native;

public static class NativeDwmApi
{
    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    public enum DwmSystemBackdropType
    {
        Auto = 0,
        None = 1,
        MicaBase = 2,
        Acrylic = 3,
        MicaAlt = 4
    }

    public static bool SetBackdrop(IntPtr hwnd, DwmSystemBackdropType backdropType)
    {
        if (hwnd == IntPtr.Zero)
            return false;

        // DWMWA_SYSTEMBACKDROP_TYPE 是 Win11 22H2 (build 22621) 起才有的属性，
        // 旧系统上调了也只会静默失败，改走 SetWindowCompositionAttribute 路径
        if (Environment.OSVersion.Version.Build < 22621)
            return SetLegacyBackdrop(hwnd, backdropType);

        int value = (int)backdropType;
        int result = DwmSetWindowAttribute(
            hwnd,
            DWMWA_SYSTEMBACKDROP_TYPE,
            ref value,
            sizeof(int));

        return result == 0;
    }

    private const int ACCENT_DISABLED                   = 1;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND   = 4;
    private const int ACCENT_ENABLE_TRANSPARENTGRADIENT = 6;
    private const int WCA_ACCENT_POLICY                 = 19;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [DllImport("user32.dll", PreserveSig = true)]
    private static extern int SetWindowCompositionAttribute(
        IntPtr hwnd,
        ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    /// <summary>
    /// Win10 兼容的背景效果：Acrylic 走 SetWindowCompositionAttribute，
    /// 其余（None/Auto）直接关掉 accent。
    /// </summary>
    private static bool SetLegacyBackdrop(IntPtr hwnd, DwmSystemBackdropType backdropType)
    {
        int accentState = backdropType switch
        {
            DwmSystemBackdropType.Acrylic => ACCENT_ENABLE_ACRYLICBLURBEHIND,
            DwmSystemBackdropType.Auto => ACCENT_ENABLE_TRANSPARENTGRADIENT,
            _ => ACCENT_DISABLED
        };

        var policy = new AccentPolicy
        {
            AccentState = accentState,
            AccentFlags = 2,
            GradientColor = 0x01000000  // A=1，亚克力底色近乎全透明
        };

        IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<AccentPolicy>());
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WCA_ACCENT_POLICY,
                Data = ptr,
                SizeOfData = Marshal.SizeOf<AccentPolicy>()
            };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public static bool SetImmersiveDarkMode(IntPtr hwnd, bool isDarkMode)
    {
        if (hwnd == IntPtr.Zero)
            return false;

        int value = isDarkMode ? 1 : 0;
        int result = DwmSetWindowAttribute(
            hwnd,
            DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref value,
            sizeof(int));

        return result == 0;
    }
}