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

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BedrockBoot.Standard.Entity.Game.Pack.Integration;

public class PackInfo
{
    [JsonPropertyName("packVersion")] public int PackVersion { get; set; } = 2;
    [JsonPropertyName("name")] public required string Name { get; set; }
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("version")] public required int[] Version { get; set; }
    [JsonPropertyName("mostAllowLicence")] public bool MostAllowLicence { get; set; }
    [JsonPropertyName("author")] public List<PackAuthor> Authors { get; set; } = [];
    [JsonPropertyName("versionInfo")] public required GameVersionInfo VersionInfo { get; set; }

    public class GameVersionInfo
    {
        [JsonPropertyName("buildType")] public required string BuildType { get; set; }
        [JsonPropertyName("version")] public required int[] Version { get; set; }
        [JsonPropertyName("versionStr")] public required string VersionStr { get; set; }
    }
}