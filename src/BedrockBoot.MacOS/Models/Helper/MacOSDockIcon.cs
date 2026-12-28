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

using System.Runtime.InteropServices;

namespace BedrockBoot.MacOS.Models.Helper;

/// <summary>
/// Applies the running process Dock icon on macOS via NSApplication.setApplicationIconImage:.
/// Covers unbundled runs (dotnet run / plain executable), where no .icns from an app bundle exists.
/// </summary>
public static partial class MacOSDockIcon
{
    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjCLib, EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport(ObjCLib, EntryPoint = "sel_registerName")]
    private static extern IntPtr SelRegisterName(string name);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg1);

    public static void Set(byte[] iconPngBytes)
    {
        var nsApp = SendPtr(ObjcGetClass("NSApplication"), SelRegisterName("sharedApplication"));
        if (nsApp == IntPtr.Zero) return;

        var nsImage = MacOSAboutPanel.CreateNSImage(iconPngBytes);
        if (nsImage == IntPtr.Zero) return;

        SendVoid_Ptr(nsApp, SelRegisterName("setApplicationIconImage:"), nsImage);
    }
}
