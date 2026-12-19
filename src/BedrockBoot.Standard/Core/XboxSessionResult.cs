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

namespace BedrockBoot.Standard.Core;

/// <summary>
///     一次 Xbox 会话申请的结果：成功时带会话载荷（UTF-8 JSON，交给游戏内的 XUser 桥），
///     失败时带原因，两者皆空表示被用户取消。
/// </summary>
public sealed record XboxSessionResult(byte[]? Payload, string? Error)
{
    public static XboxSessionResult Cancelled { get; } = new(null, null);

    public bool IsCancelled => Payload is null && Error is null;
}
