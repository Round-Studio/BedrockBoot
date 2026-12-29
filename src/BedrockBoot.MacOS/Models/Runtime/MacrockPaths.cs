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

namespace BedrockBoot.MacOS.Models.Runtime;

public static class MacrockPaths
{
    public const string LatestIndexUrl =
        "https://github.com/vincenzopio/macrock-engine/releases/latest/download/index.json";

    public const string ReleaseDownloadBaseUrl =
        "https://github.com/vincenzopio/macrock-engine/releases/download";

    public const string MacrockEngineVersion = "0.2.3";

    public const string MacrockEngineArchiveUrl =
        "https://github.com/vincenzopio/macrock-engine/releases/download/v0.2.3/macrock-engine-0.2.3.aar";

    public static string RootDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "RoundStudio", "BedrockBoot2", "MacrockEngine");

    public static string XodusDir => Path.Combine(RootDir, "xodus");
    public static string XodusServiceBinary => Path.Combine(XodusDir, "xodus-service");
    public static string XodusCliBinary => Path.Combine(XodusDir, "xodus-cli");
    public static string XodusKeychainService => "BedrockBoot.Xodus";
    public static string ManagedXodusSocket =>
        Environment.GetEnvironmentVariable("XODUS_SOCKET") ??
        $"/tmp/bedrockboot-xodus-{Environment.UserName}.sock";

    public static string BundlesDir => Path.Combine(RootDir, "bundles");
    public static string ActiveBundleLink => Path.Combine(RootDir, "current.bundle");
    public static string ActiveRuntimeDir => Path.Combine(ActiveBundleLink, "Contents", "Resources", "runtime");
    public static string WineBinary => Path.Combine(ActiveRuntimeDir, "bin", "wine");
    public static string WineServerBinary => Path.Combine(ActiveRuntimeDir, "bin", "wineserver");
    public static string SetupJsonPath => Path.Combine(ActiveRuntimeDir, "share", "macrock-engine", "prefix", "setup.json");

    public static string PrefixDir => Path.Combine(RootDir, "game_prefix");
    public static string LogsDir => Path.Combine(RootDir, "logs");
    public static string DefaultXodusSocket =>
        Environment.GetEnvironmentVariable("XODUS_SOCKET") ?? "/tmp/xodus.sock";

    public static string? FindGptkLibDir()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("MACROCK_GPTK_LIB"),
            Environment.GetEnvironmentVariable("GPTK_LIB"),
            Path.Combine(RootDir, "gptk", "lib"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Macrock", "GPTK", "lib"),
            "/Library/Application Support/Macrock/GPTK/lib",
            "/Volumes/Evaluation environment for Windows games/redist/lib"
        };

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var d3dShared = Path.Combine(candidate, "external", "libd3dshared.dylib");
            if (File.Exists(d3dShared))
                return candidate;
        }

        return null;
    }

    public static string? FindSystemWineBinary()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("MACROCK_WINE"),
            Environment.GetEnvironmentVariable("WINE"),
            Path.Combine(appData, "RoundStudio", "BedrockBoot2", "Wine", "Wine Staging.app", "Contents", "Resources", "wine", "bin", "wine"),
            Path.Combine(appData, "RoundStudio", "BedrockBoot2", "Wine", "Wine Devel.app", "Contents", "Resources", "wine", "bin", "wine"),
            Path.Combine(appData, "RoundStudio", "BedrockBoot2", "Wine", "Wine Stable.app", "Contents", "Resources", "wine", "bin", "wine"),
            "/Applications/Wine Stable.app/Contents/Resources/wine/bin/wine",
            "/Applications/Wine Staging.app/Contents/Resources/wine/bin/wine",
            "/Applications/Wine Devel.app/Contents/Resources/wine/bin/wine",
            "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine",
            "/opt/homebrew/bin/wine",
            "/opt/homebrew/bin/wine64",
            "/usr/local/bin/wine",
            "/usr/local/bin/wine64"
        };

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
