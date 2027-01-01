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
using System.Text;

namespace BedrockBoot.MacOS.Models.Game;

/// <summary>
///     Uses CoreGraphics CGWindowListCopyWindowInfo to detect visible Minecraft/Wine windows on macOS
///     without requiring Screen Recording or Accessibility permissions.
/// </summary>
public static class MacOSGameWindowDetector
{
    private const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const uint kCGWindowListOptionAll = 0;
    private const uint kCGWindowListOptionOnScreenOnly = 1 << 0;
    private const uint kCGWindowListExcludeDesktopElements = 1 << 4;
    private const uint kCGNullWindowID = 0;
    private const int kCFStringEncodingUTF8 = 0x08000100;
    private const int kCFNumberSInt32Type = 3;
    private const int kCFNumberFloat64Type = 6;

    [DllImport(CoreGraphicsLib)]
    private static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    [DllImport(CoreFoundationLib)]
    private static extern long CFArrayGetCount(IntPtr theArray);

    [DllImport(CoreFoundationLib)]
    private static extern IntPtr CFArrayGetValueAtIndex(IntPtr theArray, long idx);

    [DllImport(CoreFoundationLib)]
    private static extern IntPtr CFDictionaryGetValue(IntPtr theDict, IntPtr key);

    [DllImport(CoreFoundationLib)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, int encoding);

    [DllImport(CoreFoundationLib)]
    private static extern bool CFStringGetCString(IntPtr theString, byte[] buffer, long bufferSize, int encoding);

    [DllImport(CoreFoundationLib)]
    private static extern bool CFNumberGetValue(IntPtr number, int theType, out int valuePtr);

    [DllImport(CoreFoundationLib)]
    private static extern bool CFNumberGetValue(IntPtr number, int theType, out double valuePtr);

    [DllImport(CoreFoundationLib)]
    private static extern void CFRelease(IntPtr cf);

    private static readonly IntPtr KeyOwnerName = CFStringCreateWithCString(IntPtr.Zero, "kCGWindowOwnerName", kCFStringEncodingUTF8);
    private static readonly IntPtr KeyLayer = CFStringCreateWithCString(IntPtr.Zero, "kCGWindowLayer", kCFStringEncodingUTF8);
    private static readonly IntPtr KeyBounds = CFStringCreateWithCString(IntPtr.Zero, "kCGWindowBounds", kCFStringEncodingUTF8);
    private static readonly IntPtr KeyWidth = CFStringCreateWithCString(IntPtr.Zero, "Width", kCFStringEncodingUTF8);
    private static readonly IntPtr KeyHeight = CFStringCreateWithCString(IntPtr.Zero, "Height", kCFStringEncodingUTF8);

    /// <summary>Counts Minecraft/Wine windows currently visible on screen (used to detect launch completion).</summary>
    public static int CountVisibleMinecraftWindows() =>
        CountMinecraftWindows(onScreenOnly: true);

    /// <summary>
    ///     Counts all existing Minecraft/Wine windows including minimized or off-Space windows
    ///     (used to detect window close without falsely triggering when the user minimizes MC).
    /// </summary>
    public static int CountExistingMinecraftWindows() =>
        CountMinecraftWindows(onScreenOnly: false);

    private static int CountMinecraftWindows(bool onScreenOnly)
    {
        if (!OperatingSystem.IsMacOS())
            return 0;

        var option = kCGWindowListExcludeDesktopElements |
                     (onScreenOnly ? kCGWindowListOptionOnScreenOnly : kCGWindowListOptionAll);
        var windowList = CGWindowListCopyWindowInfo(option, kCGNullWindowID);
        if (windowList == IntPtr.Zero)
            return 0;

        try
        {
            var count = 0;
            var total = CFArrayGetCount(windowList);
            var buf = new byte[256];

            for (long i = 0; i < total; i++)
            {
                var dict = CFArrayGetValueAtIndex(windowList, i);
                if (dict == IntPtr.Zero)
                    continue;

                // Only normal application windows (layer 0).
                var layerRef = CFDictionaryGetValue(dict, KeyLayer);
                if (layerRef == IntPtr.Zero || !CFNumberGetValue(layerRef, kCFNumberSInt32Type, out int layer) || layer != 0)
                    continue;

                var ownerRef = CFDictionaryGetValue(dict, KeyOwnerName);
                if (ownerRef == IntPtr.Zero || !CFStringGetCString(ownerRef, buf, buf.Length, kCFStringEncodingUTF8))
                    continue;

                var nullIdx = Array.IndexOf(buf, (byte)0);
                var owner = Encoding.UTF8.GetString(buf, 0, nullIdx >= 0 ? nullIdx : buf.Length);
                if (!string.Equals(owner, "Minecraft", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(owner, "wine", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Filter out tiny hidden/helper Wine windows.
                var boundsRef = CFDictionaryGetValue(dict, KeyBounds);
                if (boundsRef == IntPtr.Zero)
                    continue;

                var widthRef = CFDictionaryGetValue(boundsRef, KeyWidth);
                var heightRef = CFDictionaryGetValue(boundsRef, KeyHeight);
                if (widthRef == IntPtr.Zero || heightRef == IntPtr.Zero)
                    continue;

                if (!CFNumberGetValue(widthRef, kCFNumberFloat64Type, out double width) ||
                    !CFNumberGetValue(heightRef, kCFNumberFloat64Type, out double height))
                {
                    continue;
                }

                if (width >= 200 && height >= 150)
                    count++;
            }

            return count;
        }
        catch
        {
            return 0;
        }
        finally
        {
            CFRelease(windowList);
        }
    }
}
