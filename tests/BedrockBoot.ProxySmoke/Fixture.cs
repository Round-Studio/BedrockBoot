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

using BedrockBoot.Standard.Enum.Config;

// Keep the production HTTP and download code, without the GUI or real mirror endpoints.
namespace BedrockBoot.Core.Global
{
    internal static class GlobalModel { public static FixtureConfig Config { get; } = new(); }
    internal sealed class FixtureConfig { public FixtureSettings Data { get; } = new(); }
    internal sealed class FixtureSettings
    {
        public bool IsUseStaticChunkDownload { get; set; }
        public GithubDownloadMode GithubDownloadMode { get; set; }
    }
}

namespace BedrockBoot.Localization
{
    internal static class Localizer
    {
        public static string Get(string key, params object[] args) => key + string.Join(" ", args);
    }
}

namespace BedrockBoot.Models.Global
{
    internal static class SourceList
    {
        public static string GetSourceDisplayName(string id) => id;
        public static Dictionary<string, string> UpdateDownloadSources { get; } = new()
        {
            ["Github"] = "{url}",
            ["Mirror"] = "https://mirror.invalid/{url}",
            ["Duplicate"] = "https://mirror.invalid/{url}",
            ["Route"] = "https://route.invalid/{route}"
        };
    }

    internal static class PathsList { public static string TempPath { get; set; } = null!; }
}
