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
