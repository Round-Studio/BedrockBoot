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

namespace BedrockBoot.Standard.Enum.Type;

public enum AppRunType
{
    Default,
    OpenResourcePack,
    OpenWorldPack,
    OpenTemplatePack,
    LaunchGame,
    /// <summary>XUser 会话宿主（-xuser-host）：只为已在运行/将由 IDE 启动的游戏补送 Xbox 会话，不启动游戏。</summary>
    XUserHost
}