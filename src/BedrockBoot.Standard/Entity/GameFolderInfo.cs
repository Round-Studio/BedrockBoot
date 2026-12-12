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

using System.Text.Json.Serialization;
using BedrockBoot.Standard.Entity.Game.Config;
using BedrockBoot.Standard.Enum.Type;
using Round.SDK.Entity;

namespace BedrockBoot.Standard.Entity;

public class GameFolderInfo
{
    [JsonPropertyName("gameFolderPath")] public string GameFolderPath { get; set; }
    [JsonPropertyName("gameFolderName")] public string GameFolderName { get; set; }
    [JsonPropertyName("gameSelIndex")] public int GameSelIndex { get; set; } = 0;
    [JsonPropertyName("gameFolderType")] public GameFolderType GameFolderType { get; set; } = GameFolderType.BedrockBoot;
    [JsonPropertyName("gameFolderFilter")] public GameFolderFilterType GameFolderFilter { get; set; } = GameFolderFilterType.AllTypes;

    [JsonIgnore]
    public ConfigEntity<GameFolderConfig> Config =>
        new(Path.Combine(GameFolderPath, "config", "BedrockBoot2", "config.json"));
}