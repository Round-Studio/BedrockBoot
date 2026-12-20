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
using BedrockBoot.Models.Global;

namespace BedrockBoot.Core.Models.Helper;

/// <summary>
/// 游戏安装包（.insPack）的全局缓存索引。
///
/// <para>
/// 索引文件与启动器配置文件同目录（BedrockBoot.Config/GamePackageCache.json），
/// 记录每个已缓存版本的：版本号、构建类型、文件路径、MD5、缓存时间。
/// </para>
///
/// <para>
/// 游戏包缓存本体按安装目录存放在 {目录}/version_save/{版本}.insPack。
/// 有了全局索引后，EasyDownload 在任意目录安装时都能复用其他目录中已缓存的包，
/// 不再重复下载同一版本。
/// </para>
/// </summary>
public static class GamePackageCacheIndex
{
    /// <summary>索引文件路径：与 Config.json 同目录</summary>
    public static readonly string IndexFilePath =
        Path.Combine(PathsList.RootConfigPath, "BedrockBoot.Config", "GamePackageCache.json");

    private static readonly object Gate = new();
    private static readonly string IndexLockFile = Path.Combine(PathsList.ConfigFolderPath, "GamePackageCache.index.lock");

    private static IDisposable? TryAcquireIndexLock()
    {
        for (var attempt = 0; attempt < 20; ++attempt)
        {
            if (GamePackageCacheLease.TryAcquire(IndexLockFile, exclusive: true) is { } lease) return lease;
            Thread.Sleep(25);
        }
        return null;
    }

    public class CacheEntry
    {
        [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
        [JsonPropertyName("buildType")] public string BuildType { get; set; } = string.Empty;
        [JsonPropertyName("filePath")] public string FilePath { get; set; } = string.Empty;
        [JsonPropertyName("md5")] public string Md5 { get; set; } = string.Empty;
        [JsonPropertyName("cachedTime")] public DateTime CachedTime { get; set; }
    }

    private static List<CacheEntry>? Load()
    {
        try
        {
            return JsonSerializer.Deserialize<List<CacheEntry?>>(File.ReadAllText(IndexFilePath))?
                .OfType<CacheEntry>().ToList();
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取游戏包缓存索引失败: {ex.Message}");
            return null;
        }
    }

    private static bool Save(List<CacheEntry> entries)
    {
        try
        {
            CacheFiles.WriteAtomically(IndexFilePath,
                JsonSerializer.SerializeToUtf8Bytes(entries, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"写入游戏包缓存索引失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>Returns an existing matching entry without removing entries on offline drives.</summary>
    public static CacheEntry? Find(string version, string buildType)
    {
        lock (Gate)
        {
            return Load()?.Find(x =>
                string.Equals(x.Version, version, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.BuildType, buildType, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(x.FilePath));
        }
    }

    /// <summary>Remove only the cache paths that this cleanup has deleted or confirmed missing.</summary>
    public static bool ForgetMissingFiles(IEnumerable<string> paths, IReadOnlySet<string> permittedDirectories)
    {
        // Call only under the exclusive package lease. Enumerating unrelated entries is fine,
        // but neither deleting nor probing paths outside the configured package roots is allowed.
        lock (Gate)
        {
            using var lease = TryAcquireIndexLock();
            if (lease == null) return false;
            var processed = paths.ToHashSet(CacheFiles.PathComparer);
            var entries = Load();
            if (entries == null) return false;
            var removed = entries.RemoveAll(x =>
            {
                if (string.IsNullOrWhiteSpace(x.FilePath) || !Path.IsPathFullyQualified(x.FilePath)) return false;
                try
                {
                    var path = Path.GetFullPath(x.FilePath);
                    return (processed.Contains(path) ||
                            permittedDirectories.Contains(Path.GetDirectoryName(path)!)) &&
                           string.Equals(Path.GetExtension(path), ".insPack", StringComparison.OrdinalIgnoreCase) &&
                           CacheFiles.IsKnownMissing(path);
                }
                catch (Exception ex) when (CacheFiles.IsFileError(ex))
                {
                    return false;
                }
            });
            return removed == 0 || Save(entries);
        }
    }

    /// <summary>
    /// 登记（或更新）一个缓存条目。以 版本号 + 构建类型 + 文件路径 作为去重键。
    /// </summary>
    public static void Register(string version, string buildType, string filePath, string md5)
    {
        if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

        lock (Gate)
        {
            using var lease = TryAcquireIndexLock();
            if (lease == null) return;
            var entries = Load() ?? [];

            // 同版本同路径的旧条目直接替换；同版本不同路径的条目保留（多个目录各有一份缓存是合法的），
            // 但 Find 只需要任意一份，故这里将最新登记的排到最前
            entries.RemoveAll(x =>
                string.Equals(x.Version, version, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.BuildType, buildType, StringComparison.OrdinalIgnoreCase) &&
                CacheFiles.PathComparer.Equals(x.FilePath, filePath));

            entries.Insert(0, new CacheEntry
            {
                Version = version,
                BuildType = buildType,
                FilePath = filePath,
                Md5 = md5,
                CachedTime = DateTime.Now
            });

            Save(entries);
        }
    }
}
