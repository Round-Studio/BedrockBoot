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

using System.Security.Cryptography;
using System.Text;
using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Core.Models.Helper;

public static class VersionNormalizer
{
    public static string VersionNormalize(this string version, int groupSize = 2)
    {
        if (string.IsNullOrWhiteSpace(version))
            return string.Empty;

        var parts = version.Trim().Split('.')
            .SelectMany(part => SplitGroup(part.Trim(), groupSize))
            .ToList();

        while (parts.Count > 0 && parts[^1] == 0)
            parts.RemoveAt(parts.Count - 1);

        return string.Join(".", parts);
    }

    private static IEnumerable<int> SplitGroup(string part, int groupSize)
    {
        if (part.Length <= groupSize)
        {
            yield return int.Parse(part);
            yield break;
        }

        int firstLen = part.Length % groupSize;
        if (firstLen == 0) firstLen = groupSize;

        yield return int.Parse(part.Substring(0, firstLen));
        for (int i = firstLen; i < part.Length; i += groupSize)
            yield return int.Parse(part.Substring(i, groupSize));
    }

    public static string GetVersionHash(this VersionConfig instance)
    {
        // 无清单的 GDK 实例可能以自定义目录名作为版本号，此时直接对原名计算哈希。
        var version = instance.Info.Version;
        var key = version.Split('.').All(part => part.Length > 0 && part.All(char.IsAsciiDigit))
            ? version.VersionNormalize()
            : version;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(bytes);
    }
}