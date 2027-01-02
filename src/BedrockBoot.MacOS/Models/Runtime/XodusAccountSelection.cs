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
using BedrockBoot.Standard.Interface.Platform.Game;

namespace BedrockBoot.MacOS.Models.Runtime;

public sealed class XodusAccountProfile
{
    [JsonPropertyName("id")] public string Id { get; set; } = "default";
    [JsonPropertyName("name")] public string Name { get; set; } = "默认账号";
    [JsonPropertyName("keychainService")] public string KeychainService { get; set; } = MacrockPaths.XodusKeychainService;
    [JsonPropertyName("boundBuid")] public string? BoundBuid { get; set; }
    [JsonPropertyName("verifiedXuid")] public string? VerifiedXuid { get; set; }
}

public sealed class XodusProfilesStore
{
    [JsonPropertyName("activeProfileId")] public string ActiveProfileId { get; set; } = "default";
    [JsonPropertyName("profiles")] public List<XodusAccountProfile> Profiles { get; set; } = new();
}

internal static class XodusAccountSelection
{
    internal static XodusAccountProfile ResolveProfile(XodusProfilesStore store, string buid, string? gamertag)
    {
        if (string.IsNullOrWhiteSpace(buid))
            throw new InvalidOperationException("所选账户缺少标识，请在账户管理中重新登录该账户。");

        var matches = store.Profiles.Where(p => string.Equals(p.BoundBuid, buid, StringComparison.Ordinal)).ToList();
        if (matches.Count == 0 && !string.IsNullOrWhiteSpace(gamertag))
        {
            matches = store.Profiles.Where(p => string.IsNullOrEmpty(p.BoundBuid) &&
                string.Equals(p.Name, gamertag, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (matches.Count != 1 || string.IsNullOrWhiteSpace(matches[0].KeychainService) ||
            store.Profiles.Count(p => string.Equals(p.KeychainService, matches[0].KeychainService, StringComparison.Ordinal)) != 1)
        {
            throw new LaunchFailure("XODUS_ACCOUNT_PROFILE_NOT_FOUND", "Launch.Failure.XodusAccountProfile");
        }

        return matches[0];
    }

    internal static bool CanReuseService(string? runningService, string requestedService) =>
        !string.IsNullOrWhiteSpace(runningService) &&
        string.Equals(runningService, requestedService, StringComparison.Ordinal);

    internal static void EnsureMatchingXboxAccount(string? expectedXuid, string? actualXuid)
    {
        if (string.IsNullOrWhiteSpace(expectedXuid) || string.IsNullOrWhiteSpace(actualXuid) ||
            !string.Equals(expectedXuid, actualXuid, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("微软登录结果与本次选择的 Xbox 账户不一致，请在账户管理中重新登录所选账户。");
        }
    }

    internal static string SessionLogPrefix(string keychainService, int processId) =>
        $"[service={JsonSerializer.Serialize(keychainService)}, pid={processId}] ";

    internal static bool LastSessionHadAuthRefusal(IEnumerable<string> lines, string keychainService)
    {
        var servicePrefix = $"[service={JsonSerializer.Serialize(keychainService)}, pid=";
        string? sessionPrefix = null;
        var refused = false;
        foreach (var line in lines)
        {
            if (!line.StartsWith(servicePrefix, StringComparison.Ordinal))
                continue;
            var prefixEnd = line.IndexOf("] ", servicePrefix.Length, StringComparison.Ordinal);
            if (prefixEnd < 0)
                continue;
            var prefix = line[..(prefixEnd + 2)];
            var message = line[(prefixEnd + 2)..];
            if (message.Contains("xodus-service started", StringComparison.Ordinal))
            {
                sessionPrefix = prefix;
                refused = false;
                continue;
            }

            if (!string.Equals(prefix, sessionPrefix, StringComparison.Ordinal))
                continue;

            if (message.Contains("refused the user's token", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("need signing in again", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("entry not found", StringComparison.OrdinalIgnoreCase))
                refused = true;
            else if (message.Contains("Game license for ", StringComparison.Ordinal))
                refused = false;
        }

        return refused;
    }
}
