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

using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;
using BedrockLauncher.Core;

namespace BedrockBoot.Standard.Helper;

public static class InstanceIconHelper
{
    public static bool IsPixelArt(string uri) => uri is "avares://BedrockBoot/Assets/Icon/Logo/Grass.png"
        or "avares://BedrockBoot/Assets/Icon/Logo/GrassScript.png"
        or "avares://BedrockBoot/Assets/Icon/Logo/Worktable.png"
        or "avares://BedrockBoot/Assets/Icon/Logo/Stone.png"
        or "avares://BedrockBoot/Assets/Icon/Logo/EndlandStone.png";

    public static string GetDefaultIconUrl(VersionConfig conf) =>
        conf.Info.VersionType == MinecraftGameTypeVersion.Release
            ? "avares://BedrockBoot/Assets/Icon/Logo/Grass.png"
            : "avares://BedrockBoot/Assets/Icon/Logo/GrassScript.png";

    public static string GetIconUrl(VersionConfig conf)
    {
        return conf.Info.GameIconType switch
        {
            GameIconType.Customization => string.IsNullOrEmpty(conf.Info.GameIconPath)
                ? GetDefaultIconUrl(conf)
                : conf.Info.GameIconPath,
            GameIconType.Default => GetDefaultIconUrl(conf),
            GameIconType.Grass => "avares://BedrockBoot/Assets/Icon/Logo/Grass.png",
            GameIconType.GrassScript => "avares://BedrockBoot/Assets/Icon/Logo/GrassScript.png",
            GameIconType.Worktable => "avares://BedrockBoot/Assets/Icon/Logo/Worktable.png",
            GameIconType.Stone => "avares://BedrockBoot/Assets/Icon/Logo/Stone.png",
            GameIconType.EndlandStone => "avares://BedrockBoot/Assets/Icon/Logo/EndlandStone.png",
            GameIconType.Cs2 => "avares://BedrockBoot/Assets/Icon/Logo/Cs2.png",
            GameIconType.Falcons => "avares://BedrockBoot/Assets/Icon/Logo/Falcons.png",
            _ => GetDefaultIconUrl(conf)
        };
    }
}
