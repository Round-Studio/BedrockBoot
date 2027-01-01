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
/// Opens the native AppKit standard About panel on macOS without creating a secondary
/// Avalonia/Metal window (avoids NVMTL first-frame drops and UI-thread stalls).
/// </summary>
public static partial class MacOSAboutPanel
{
    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjCLib, EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport(ObjCLib, EntryPoint = "sel_registerName")]
    private static extern IntPtr SelRegisterName(string name);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr_Utf8(IntPtr receiver, IntPtr selector, IntPtr utf8Str);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr_Ptr_Nuint(IntPtr receiver, IntPtr selector, IntPtr bytes, nuint length);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid_Ptr_Ptr(IntPtr receiver, IntPtr selector, IntPtr obj, IntPtr key);

    public static void Show(
        string appName,
        string version,
        string? subtitle = null,
        string? copyright = null,
        byte[]? iconPngBytes = null)
    {
        var nsAppClass = ObjcGetClass("NSApplication");
        var nsApp = SendPtr(nsAppClass, SelRegisterName("sharedApplication"));
        if (nsApp == IntPtr.Zero) return;

        var dictClass = ObjcGetClass("NSMutableDictionary");
        var dict = SendPtr(dictClass, SelRegisterName("dictionary"));
        var setObjectSel = SelRegisterName("setObject:forKey:");

        SetString(dict, setObjectSel, "ApplicationName", appName);
        SetString(dict, setObjectSel, "ApplicationVersion", version);
        SetString(dict, setObjectSel, "Version", subtitle ?? "Minecraft Bedrock Edition");

        if (!string.IsNullOrWhiteSpace(copyright))
        {
            // NSAboutPanelOptionCredits accepts NSAttributedString (which supports Copyright cleanly across macOS versions).
            var creditsAttr = CreateNSAttributedString(copyright);
            var key = CreateNSString("Credits");
            if (creditsAttr != IntPtr.Zero && key != IntPtr.Zero)
                SendVoid_Ptr_Ptr(dict, setObjectSel, creditsAttr, key);
        }

        if (iconPngBytes is { Length: > 0 })
        {
            var nsImage = CreateNSImage(iconPngBytes);
            var key = CreateNSString("ApplicationIcon");
            if (nsImage != IntPtr.Zero && key != IntPtr.Zero)
                SendVoid_Ptr_Ptr(dict, setObjectSel, nsImage, key);
        }

        SendVoid_Ptr(nsApp, SelRegisterName("orderFrontStandardAboutPanelWithOptions:"), dict);
    }

    private static void SetString(IntPtr dict, IntPtr setObjectSel, string key, string value)
    {
        var nsKey = CreateNSString(key);
        var nsVal = CreateNSString(value);
        if (nsKey != IntPtr.Zero && nsVal != IntPtr.Zero)
            SendVoid_Ptr_Ptr(dict, setObjectSel, nsVal, nsKey);
    }

    private static IntPtr CreateNSString(string text)
    {
        var nsStringClass = ObjcGetClass("NSString");
        var ptr = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            return SendPtr_Utf8(nsStringClass, SelRegisterName("stringWithUTF8String:"), ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    private static IntPtr CreateNSAttributedString(string text)
    {
        var nsAttrClass = ObjcGetClass("NSAttributedString");
        var alloc = SendPtr(nsAttrClass, SelRegisterName("alloc"));
        var nsText = CreateNSString(text);
        return alloc != IntPtr.Zero && nsText != IntPtr.Zero
            ? SendPtr_Ptr(alloc, SelRegisterName("initWithString:"), nsText)
            : IntPtr.Zero;
    }

    internal static IntPtr CreateNSImage(byte[] pngBytes)
    {
        var handle = GCHandle.Alloc(pngBytes, GCHandleType.Pinned);
        try
        {
            var nsDataClass = ObjcGetClass("NSData");
            var data = SendPtr_Ptr_Nuint(
                nsDataClass,
                SelRegisterName("dataWithBytes:length:"),
                handle.AddrOfPinnedObject(),
                (nuint)pngBytes.Length);
            if (data == IntPtr.Zero) return IntPtr.Zero;

            var nsImageClass = ObjcGetClass("NSImage");
            var alloc = SendPtr(nsImageClass, SelRegisterName("alloc"));
            return alloc != IntPtr.Zero
                ? SendPtr_Ptr(alloc, SelRegisterName("initWithData:"), data)
                : IntPtr.Zero;
        }
        finally
        {
            handle.Free();
        }
    }
}
