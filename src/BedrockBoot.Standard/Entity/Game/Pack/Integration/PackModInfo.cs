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

public class PackMods
{
    [JsonPropertyName("dll.mods")] public Dictionary<string, PackModInfo> Dll { get; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonPropertyName("ll.mods")] public Dictionary<string, PackLeviMod> Levi { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public class PackModInfo
{
    [JsonPropertyName("file")] public required string File { get; set; }
    [JsonPropertyName("type")] public required string Type { get; set; }
    [JsonPropertyName("delay")] public int Delay { get; set; }
    [JsonPropertyName("info")] public PackModSource? Info { get; set; }
}

public class PackLeviMod
{
    [JsonPropertyName("name")] public required string Name { get; set; }
    [JsonPropertyName("minLeviLaminaVersion")] public int[]? MinLeviLaminaVersion { get; set; }
    [JsonPropertyName("info")] public PackModSource? Info { get; set; }
}

public class PackModSource
{
    [JsonPropertyName("source")] public required string Source { get; set; }
    [JsonPropertyName("releaseTag")] public string? ReleaseTag { get; set; }
    [JsonPropertyName("version")] public int[]? Version { get; set; }
    [JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Name { get; set; }
    [JsonPropertyName("manifest"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Manifest { get; set; }
}