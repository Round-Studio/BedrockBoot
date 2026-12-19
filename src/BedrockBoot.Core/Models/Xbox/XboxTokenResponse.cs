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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace BedrockBoot.Core.Models.Xbox;

/// <summary>
///     Xbox 认证服务（device/user/xsts/sisu）的令牌响应。
///     定义在这里供披风的 XboxMcAuthClient 与 Windows 侧的多账户认证共用。
/// </summary>
public sealed class XboxTokenResponse
{
    [JsonPropertyName("Token")]
    public string Token { get; init; } = string.Empty;

    [JsonPropertyName("NotAfter")]
    public string NotAfter { get; init; } = string.Empty;

    [JsonPropertyName("DisplayClaims")]
    public XboxDisplayClaims DisplayClaims { get; init; } = new();
}

public sealed class XboxDisplayClaims
{
    /// <summary>xui 数组每项是一个键值都为字符串的对象（xid / gtg / uhs / agg …）。</summary>
    [JsonPropertyName("xui")]
    public List<Dictionary<string, JsonElement>> Xui { get; init; } = [];

    /// <summary>xti 对象：标题令牌的 tid 字段在这里。</summary>
    [JsonPropertyName("xti")]
    public Dictionary<string, JsonElement>? Xti { get; init; }
}
