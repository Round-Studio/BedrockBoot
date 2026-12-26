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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BedrockBoot.Core.Models.Xbox;
using BedrockBoot.Models.Account.Microsoft;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum;

namespace BedrockBoot.Models.Helper;

/// <summary>按本次加载时已知的 Xbox 资料解析 GDK Users 目录。显示名不能作为文件路径。</summary>
public sealed class GdkUserFolderHelper
{
    private readonly Dictionary<string, (ulong Xuid, string Gamertag)?> _profiles = new();

    public static string GetFolderId(ulong xuid)
    {
        // RFC 9923 FNV-1（不是 FNV-1a）：十进制 ASCII 数字，先乘再异或，按 64 位回绕。
        var hash = 14695981039346656037UL;
        foreach (var digit in xuid.ToString(CultureInfo.InvariantCulture))
            hash = unchecked(hash * 1099511628211UL) ^ (byte)digit;
        return hash.ToString(CultureInfo.InvariantCulture);
    }

    public static List<UserFolderItem> GetItems(VersionConfig config, IEnumerable<string> folders,
        GdkUserFolderHelper? helper = null)
    {
        var items = new List<UserFolderItem>();
        var root = IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.UserFolder);
        foreach (var folder in folders)
        {
            var displayName = folder;
            if (root.Length > 0 && ulong.TryParse(folder, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                helper ??= new GdkUserFolderHelper(GetKnownProfiles());
                // OptionFolder 会创建不存在的目录；仅展示时不应写入游戏目录。
                var options = Path.Combine(root, folder, "games", "com.mojang", "minecraftpe", "options.txt");
                displayName = helper.GetDisplayName(folder, options);
            }
            items.Add(new UserFolderItem(folder, displayName));
        }
        return items;
    }

    internal static IEnumerable<(string? Xuid, string? Gamertag)> GetKnownProfiles()
    {
        if (MsAccountManager.Accounts?.Accounts is { } accounts)
            foreach (var account in accounts)
                yield return (account.Xuid, account.UserName);

        if (GlobalModel.XboxUserInfo is { } current)
            yield return (current.XUID, current.Gamertag);
        foreach (var user in XboxLoginStatusChecker.GetLocalXboxUsers())
            yield return (user.XUID, user.Gamertag);
    }

    public GdkUserFolderHelper(IEnumerable<(string? Xuid, string? Gamertag)> profiles)
    {
        foreach (var (id, tag) in profiles)
        {
            if (!ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var xuid) || xuid == 0)
                continue;

            var folder = GetFolderId(xuid);
            var name = tag?.Trim() ?? string.Empty;
            if (_profiles.TryGetValue(folder, out var existing))
            {
                // 哈希碰撞或同一 XUID 对应多个名字：保留冲突标记，不能被后来的记录覆盖。
                if (existing is not { } known) continue;
                if (known.Xuid != xuid || (known.Gamertag.Length > 0 && name.Length > 0 && known.Gamertag != name))
                {
                    _profiles[folder] = null;
                    continue;
                }
                if (name.Length == 0) continue;
            }
            _profiles[folder] = (xuid, name);
        }
    }

    public string GetDisplayName(string folder, string optionsPath)
    {
        // Shared、非数字目录及没有可靠资料的目录均不读取配置。
        if (!_profiles.TryGetValue(folder, out var match) || match is not { } profile || profile.Gamertag.Length == 0)
            return folder;

        try
        {
            foreach (var line in File.ReadLines(optionsPath))
            {
                var separator = line.IndexOf(':');
                if (separator < 0 || !line.AsSpan(0, separator).Trim().SequenceEqual("last_xuid")) continue;

                // 候选已通过正向哈希匹配目录，每一条 last_xuid 都必须与它相符。
                if (!ulong.TryParse(line.AsSpan(separator + 1).Trim(), NumberStyles.None,
                        CultureInfo.InvariantCulture, out var lastXuid) || lastXuid != profile.Xuid)
                    return folder;
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return folder;
        }

        return profile.Gamertag;
    }
}

public sealed record UserFolderItem(string Folder, string DisplayName)
{
    public override string ToString() => DisplayName;
}
