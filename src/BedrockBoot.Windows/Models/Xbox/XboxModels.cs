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
using BedrockBoot.Core.Models.Xbox;

namespace BedrockBoot.Windows.Models.Xbox;

public sealed record XboxProfile(
    string Xuid,
    string Gamertag,
    string DisplayName,
    string? Gamerscore,
    string? AvatarUrl);

public sealed record XboxToken(string Value, string NotAfter);

public sealed record XboxClaims(
    string? Xuid,
    string? Gamertag,
    string? UserHash,
    string? AgeGroup,
    string? ModernGamertag,
    string? ModernGamertagSuffix,
    string? UniqueModernGamertag,
    string? Privileges);

public sealed record XboxTokenWithClaims(XboxToken Token, XboxClaims Claims);

public sealed class XboxSisuResponse
{
    [JsonPropertyName("AuthorizationToken")]
    public XboxTokenResponse AuthorizationToken { get; init; } = new();
}

public sealed class XboxProfileResponse
{
    [JsonPropertyName("profileUsers")]
    public List<XboxProfileUser> ProfileUsers { get; init; } = [];
}

public sealed class XboxProfileUser
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("settings")]
    public List<XboxProfileSetting> Settings { get; init; } = [];
}

public sealed class XboxProfileSetting
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("value")]
    public string Value { get; init; } = string.Empty;
}
