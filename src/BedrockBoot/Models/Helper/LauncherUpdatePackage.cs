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

namespace BedrockBoot.Models.Helper;

/// <summary>Names of launcher update packages published by the release workflows.</summary>
public static class LauncherUpdatePackage
{
    public static OSPlatform CurrentPlatform =>
        OperatingSystem.IsWindows() ? OSPlatform.Windows :
        OperatingSystem.IsLinux() ? OSPlatform.Linux :
        OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Create("UNKNOWN");

    public static string? AssetName => GetAssetName(CurrentPlatform, RuntimeInformation.ProcessArchitecture);

    public static string? ArtifactName => GetArtifactName(CurrentPlatform, RuntimeInformation.ProcessArchitecture);

    public static string? GetAssetName(OSPlatform platform, Architecture architecture)
    {
        // Windows and Linux continue to use their existing x64 packages.
        if (platform == OSPlatform.Windows) return "BedrockBoot-x86_64-win.exe";
        if (platform == OSPlatform.Linux) return "BedrockBoot-x86_64-linux.AppImage";
        if (platform != OSPlatform.OSX) return null;

        return architecture switch
        {
            Architecture.Arm64 => "BedrockBoot-arm64-macos.dmg",
            Architecture.X64 => "BedrockBoot-x86_64-macos.dmg",
            _ => null
        };
    }

    public static string? GetArtifactName(OSPlatform platform, Architecture architecture)
    {
        if (platform == OSPlatform.Windows) return "windows-artifact";
        if (platform == OSPlatform.Linux) return "linux-artifact";
        if (platform != OSPlatform.OSX) return null;

        return architecture switch
        {
            Architecture.Arm64 => "macos-osx-arm64-artifact",
            Architecture.X64 => "macos-osx-x64-artifact",
            _ => null
        };
    }

    public static bool MatchesAsset(string name, OSPlatform platform, Architecture architecture) =>
        GetAssetName(platform, architecture) is { } expected &&
        string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    public static bool MatchesArtifact(string name, bool expired, OSPlatform platform, Architecture architecture) =>
        !expired && GetArtifactName(platform, architecture) is { } expected &&
        string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
}
