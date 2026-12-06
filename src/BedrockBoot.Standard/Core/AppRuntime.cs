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

namespace BedrockBoot.Standard.Core;

/// <summary>
///     运行期平台形态判定：桌面（Windows/Linux/macOS）还是移动（Android/iOS）。
///     编译期的平台宏（WINDOWS/LINUX/ANDROID）负责裁剪代码，
///     这里负责在运行时把两种形态区分开，供共享代码做行为分支。
/// </summary>
public static class AppRuntime
{
    /// <summary>当前运行在移动端（Android/iOS）。</summary>
    public static bool IsMobile =>
        OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    /// <summary>当前运行在桌面端。</summary>
    public static bool IsDesktop => !IsMobile;

    /// <summary>当前运行在 Android 上。</summary>
    public static bool IsAndroid => OperatingSystem.IsAndroid();
}
