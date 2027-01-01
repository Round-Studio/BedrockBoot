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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Core.Global;
using BedrockLauncher.Core;
using Round.SDK.Entity;

namespace BedrockBoot.Core.Models.Helper;

public static class GameInfoHelper
{
    private const string ConfigSubPath = "config/BedrockBoot2";
    private const string ConfigFileName = "config.json";
    private const string IndexFileName = "index.json";

    private static readonly ConcurrentDictionary<string, int> DeletingInstances = new(CacheFiles.PathComparer);

    public const string LauncherDirectoryEntry = ".";

    public static IDisposable BeginInstanceDeletion(string? versionPath)
    {
        var normalized = NormalizeGamePath(versionPath);
        if (normalized == null)
            return EmptyDisposable.Instance;

        DeletingInstances.AddOrUpdate(normalized, 1, static (_, count) => count + 1);
        return new DeletionScope(normalized);
    }

    public static bool IsDeletingInstance(string? path)
    {
        var normalized = NormalizeGamePath(path);
        return normalized != null && DeletingInstances.ContainsKey(normalized);
    }

    public static bool IsPathInsideDeletingInstance(string? path)
    {
        var normalized = NormalizeGamePath(path);
        if (normalized == null || DeletingInstances.IsEmpty)
            return false;

        foreach (var deleting in DeletingInstances.Keys)
        {
            if (string.Equals(normalized, deleting, GamePathComparison))
                return true;

            var prefix = Path.EndsInDirectorySeparator(deleting)
                ? deleting
                : deleting + Path.DirectorySeparatorChar;
            if (normalized.StartsWith(prefix, GamePathComparison))
                return true;
        }

        return false;
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Instance = new();
        public void Dispose() { }
    }

    private sealed class DeletionScope(string normalizedPath) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            while (DeletingInstances.TryGetValue(normalizedPath, out var count))
            {
                if (count <= 1)
                {
                    if (DeletingInstances.TryRemove(new KeyValuePair<string, int>(normalizedPath, count)))
                        return;
                }
                else if (DeletingInstances.TryUpdate(normalizedPath, count - 1, count))
                {
                    return;
                }
            }
        }
    }

    public static bool IsLauncherDirectoryEntry(string? path) =>
        Path.TrimEndingDirectorySeparator(path ?? string.Empty) == LauncherDirectoryEntry;

    private static string LauncherDirectory
    {
        get
        {
            if (OperatingSystem.IsLinux() &&
                Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage &&
                Path.IsPathFullyQualified(appImage))
                return Path.GetDirectoryName(appImage) ?? AppContext.BaseDirectory;

            return AppContext.BaseDirectory;
        }
    }

    public static string ResolveGamePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;

        // “.” 表示启动器所在目录，AppImage 解包目录不适合保存游戏。
        if (IsLauncherDirectoryEntry(path) || OperatingSystem.IsWindows())
            return Path.GetFullPath(path, LauncherDirectory);

        return Path.GetFullPath(path);
    }

    private static string? NormalizeGamePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            return Path.TrimEndingDirectorySeparator(ResolveGamePath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public static string? GetExistingGameDirectory(string? path)
    {
        var fullPath = NormalizeGamePath(path);
        return Directory.Exists(fullPath) ? fullPath : null;
    }

    public static bool IsGameFolderRegistered(string path) => FindGameFolder(path) != null;

    private static GameFolderInfo? FindGameFolder(string path)
    {
        var folders = GlobalModel.Config?.Data?.GameFolders;
        if (folders == null) return null;
        var exactMatch = folders.Find(folder => folder.GameFolderPath == path);
        if (exactMatch != null) return exactMatch;

        var fullPath = NormalizeGamePath(path);
        return fullPath == null ? null : folders.Find(folder =>
            string.Equals(NormalizeGamePath(folder.GameFolderPath), fullPath, GamePathComparison));
    }

    public static string GetVersionsPath(string gameFolder) =>
        Path.Combine(ResolveGamePath(gameFolder), GetGameFolderRootName(gameFolder));

    private static StringComparison GamePathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string GetGameFolderRootName(string gameFolder)
    {
        var type = FindGameFolder(gameFolder)?.GameFolderType ?? GameFolderType.BedrockBoot;
        var bedrockVersionsPath = type == GameFolderType.BedrockBoot
            ? "bedrock_versions"
            : "versions";

        return bedrockVersionsPath;
    }

    /// <summary>
    /// 获取版本配置列表
    /// </summary>
    public static List<VersionConfig> GetVersionConfigs(string gameFolder) => GetVersionConfigs(gameFolder, false);

    // An unreadable folder must not be treated as an invitation to install a new game.
    public static List<VersionConfig> GetVersionConfigs(string gameFolder, bool verifyEmpty)
    {
        var bedrockVersionsPath = GetVersionsPath(gameFolder);

        if (!Directory.Exists(bedrockVersionsPath))
        {
            // Directory.Exists 会把访问受限也当成不存在。先确认游戏根目录可读，
            // 再判断是否仅缺少尚未创建的版本子目录。
            if (verifyEmpty && OperatingSystem.IsMacOS())
                _ = Directory.EnumerateFileSystemEntries(ResolveGamePath(gameFolder)).Any();

            if (verifyEmpty && !CacheFiles.IsKnownMissing(bedrockVersionsPath))
                throw new IOException(bedrockVersionsPath);
            return new List<VersionConfig>();
        }

        // 使用 EnumerateDirectories 提高大目录下的性能
        // 物化目录列表：保留原始顺序作为索引
        var dirs = Directory.EnumerateDirectories(bedrockVersionsPath).ToList();

        // 预分配按原始顺序的槽位数组：每个并行任务写入自己的 index，
        // 最终按顺序遍历即可保证与目录枚举顺序一致
        var slots = new VersionConfig?[dirs.Count];
        var errors = new ConcurrentBag<string>();

        Parallel.For(0, dirs.Count, new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount)
        }, i =>
        {
            if (IsDeletingInstance(dirs[i])) return;

            try
            {
                var config = GetVersionConfig(dirs[i]);
                if (config?.Info != null &&
                    !string.IsNullOrEmpty(config.Info.VersionName) &&
                    !string.IsNullOrEmpty(config.Info.Version))
                {
                    slots[i] = config;
                }
            }
            catch (Exception ex)
            {
                errors.Add($@"Read {dirs[i]}: {ex.Message}");
            }
        });

        foreach (var err in errors) Console.WriteLine(err);

        var result = new List<VersionConfig>(slots.Length);
        for (var i = 0; i < slots.Length; i++)
            if (slots[i] != null)
                result.Add(slots[i]);

        if (verifyEmpty && result.Count == 0 && !errors.IsEmpty) throw new IOException(errors.First());
        Console.WriteLine($@"共获取到 {result.Count} 个实例");
        return result;
    }

    /// <summary>
    /// 获取版本配置列表 (异步版本)
    /// </summary>
    public static async Task<List<VersionConfig>> GetVersionConfigsAsync(string gameFolder)
    {
        return await Task.Run(() => GetVersionConfigs(gameFolder));
    }

    public static VersionConfig GetVersionConfig(string gamePath) => GetVersionConfig(gamePath, false);

    /// <summary>
    /// 获取单个版本的详细配置
    /// </summary>
    public static VersionConfig GetVersionConfig(string gamePath, bool isDebug = false)
    {
        // 目录不存在（例如实例已被删除、解压目录还没落地）或正在删除时直接放弃，
        // 后面的 EnumerateFiles 会抛 DirectoryNotFoundException 或与删除流程竞态重建 config。
        if (string.IsNullOrWhiteSpace(gamePath)) return null;
        gamePath = ResolveGamePath(gamePath);
        if (IsDeletingInstance(gamePath)) return null;
        if (!Directory.Exists(gamePath)) return null;

        var configDir = Path.Combine(gamePath, ConfigSubPath);
        var configJsonPath = Path.Combine(configDir, ConfigFileName);

        // isSave: false —— 读取阶段一律不落盘。
        // 旧实现在这里会先写一份「默认配置」再去解析清单，一旦解析失败就会在磁盘上
        // 留下没有 info 段的 config.json，之后每次读取都在取 data.Info.* 时抛 NRE。
        var configEntity = new ConfigEntity<VersionConfig>(configJsonPath, false);
        var needSave = !File.Exists(configJsonPath);

        var data = configEntity.Data ??= new VersionConfig();

        // JSON 里显式的 "config": null 会把属性初始化器建的默认值覆盖成 null
        data.Config ??= new VersionConfig.VersionConfigEntry();
        data.PlayerData ??= new VersionConfig.PlayerDataEntry();
        data.VersionStatus ??= new VersionConfig.VersionStatusEntry();

        // info 缺失（配置被写坏 / 手写配置）时尝试用清单重建；
        // 重建不出来说明这个目录还不是有效实例（多半是解压到一半），交给下次刷新
        if (IsVersionInfoIncomplete(data.Info))
        {
            var rebuilt = TryCreateVersionInfo(gamePath);
            if (rebuilt == null) return null;

            data.Info = rebuilt;
            needSave = true;
        }

        // 绑定运行时路径
        var bodyFile = GetBodyFile(gamePath);
        if (string.IsNullOrEmpty(bodyFile) && !isDebug) return null;

        data.VersionPath = gamePath;
        data.VersionsRootPath = Path.GetFullPath(Path.Combine(gamePath, "..", ".."));
        data.VersionHash = data.GetVersionHash();
        data.BodyFile = bodyFile;

        if (data.Config.IsVersionIsolated && OperatingSystem.IsLinux())
        {
            data.Config.IsVersionIsolated = false;
            needSave = true;
        }

        data.GameTags = new()
        {
            $"Minecraft {data.Info.Version}",
            OperatingSystem.IsMacOS() ? $"Wine{data.Info.BuildType}" : $"Win{data.Info.BuildType}",
            $"{data.Info.VersionType} Version"
        };
        if (IsInstallModLoader(gamePath))
            data.GameTags.Add("LeviLamina");

        if (needSave)
        {
            if (IsDeletingInstance(gamePath)) return null;
            SaveVersionConfig(data);
        }

        return data;
    }

    public static VersionConfig? ReadInstalledStorageConfig(string gamePath)
    {
        var bodyFile = GetBodyFile(gamePath);
        if (string.IsNullOrEmpty(bodyFile) ||
            CacheFiles.Describe(gamePath, Path.Combine(gamePath, bodyFile)) == null)
            return null;

        var configDirectory = Path.Combine(gamePath, ConfigSubPath);
        var configPath = Path.Combine(configDirectory, ConfigFileName);
        if (CacheFiles.Describe(configDirectory, configPath) != null)
        {
            try
            {
                var data = ConfigEntity<VersionConfig>.JsonDeserialize(File.ReadAllText(configPath));
                if (data != null && !IsVersionInfoIncomplete(data.Info))
                {
                    data.VersionPath = gamePath;
                    data.Config ??= new VersionConfig.VersionConfigEntry();
                    if (OperatingSystem.IsLinux()) data.Config.IsVersionIsolated = false;
                    return data;
                }
            }
            catch (Exception ex) when (ex is JsonException || CacheFiles.IsFileError(ex))
            {
                Console.WriteLine($"Could not read installed version metadata: {configPath} ({ex.Message})");
            }
        }

        var info = TryCreateVersionInfo(gamePath, skipLinkedMetadata: true);
        if (info == null) return null;
        var fallback = new VersionConfig { Info = info, VersionPath = gamePath };
        if (OperatingSystem.IsLinux()) fallback.Config.IsVersionIsolated = false;
        return fallback;
    }

    /// <summary>
    /// info 是否不可用。Version / VersionName 是实例列表、启动参数、标签的基础字段，
    /// 任一为空都算不完整，不能拿去拼字符串。
    /// </summary>
    private static bool IsVersionInfoIncomplete(VersionConfig.VersionInfo? info)
    {
        return info == null ||
               string.IsNullOrEmpty(info.Version) ||
               string.IsNullOrEmpty(info.VersionName);
    }

    /// <summary>
    /// 从安装目录重建 info：
    /// UWP 走 appxmanifest.xml；GDK 包没有清单，退化用文件夹名当版本号（与下载器写入的规则一致）。
    /// 任何读取/解析异常都返回 null —— 解压过程中清单可能只写了一半，不能把异常往上抛，
    /// 更不能留下残缺配置。
    /// </summary>
    private static VersionConfig.VersionInfo? TryCreateVersionInfo(string gamePath, bool skipLinkedMetadata = false)
    {
        var gdkPath = Path.Combine(gamePath, "MicrosoftGame.Config");
        var isGdk = skipLinkedMetadata ? CacheFiles.Describe(gamePath, gdkPath) != null : File.Exists(gdkPath);
        var manifestPath = Path.Combine(gamePath, "appxmanifest.xml");

        if (skipLinkedMetadata ? CacheFiles.Describe(gamePath, manifestPath) != null : File.Exists(manifestPath))
        {
            try
            {
                var manifest = PackageIdentity.ParseFromXml(File.ReadAllText(manifestPath));
                if (manifest != null && !string.IsNullOrEmpty(manifest.Version))
                    return new VersionConfig.VersionInfo
                    {
                        Version = manifest.Version,
                        VersionName = Path.GetFileName(gamePath),
                        BuildType = isGdk ? MinecraftBuildTypeVersion.GDK : MinecraftBuildTypeVersion.UWP,
                        VersionType = GetVersionTypeWithPackName(manifest.Name)
                    };

                Console.WriteLine($@"清单缺少 Identity 节点：{manifestPath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"解析清单失败：{manifestPath} - {ex.Message}");
            }
        }

        if (!isGdk) return null;

        var folderName = Path.GetFileName(gamePath);
        if (string.IsNullOrEmpty(folderName)) return null;

        return new VersionConfig.VersionInfo
        {
            Version = folderName,
            VersionName = folderName,
            BuildType = MinecraftBuildTypeVersion.GDK,
            VersionType = GetVersionTypeWithPackName(folderName)
        };
    }

    private static bool IsInstallModLoader(string path)
    {
        var preLoadFile = Path.Combine(path, "config", "BedrockBoot2", "levilamina", "preloader",
            "bin", "PreLoader.dll");
        var bedrockRuntime = Path.Combine(path, "config", "BedrockBoot2", "levilamina",
            "bedrock_runtime_data");
        var levilaminaMainFile = Path.Combine(path, "config", "BedrockBoot2", "levilamina",
            "ll.mods", "LeviLamina", "LeviLamina.dll");

        return File.Exists(preLoadFile) && File.Exists(bedrockRuntime) && File.Exists(levilaminaMainFile);
    }

    /// <summary>
    /// 寻找 Minecraft 执行文件
    /// </summary>
    public static string GetBodyFile(string gamePath)
    {
        // 仅搜索顶级目录，避免递归产生的性能消耗
        // 用 FirstOrDefault 提前终止，无需物化为 List
        var exeFile = Directory.EnumerateFiles(gamePath, "Minecraft*.exe").FirstOrDefault();

        if (exeFile == null) return string.Empty;

        return Path.GetFileName(exeFile);
    }

    public static MinecraftGameTypeVersion GetVersionTypeWithPackName(string packName)
    {
        if (string.IsNullOrEmpty(packName)) return MinecraftGameTypeVersion.Release;

        // 使用 Contains 的 StringComparison 忽略大小写，效率更高
        if (packName.Contains("preview", StringComparison.OrdinalIgnoreCase) ||
            packName.Contains("beta", StringComparison.OrdinalIgnoreCase))
        {
            return MinecraftGameTypeVersion.Preview;
        }

        return MinecraftGameTypeVersion.Release;
    }

    public static void SaveVersionConfig(VersionConfig config)
    {
        if (config == null || string.IsNullOrEmpty(config.VersionPath)) return;
        if (IsDeletingInstance(config.VersionPath)) return;

        var configDir = Path.Combine(config.VersionPath, ConfigSubPath);
        var configJsonPath = Path.Combine(configDir, ConfigFileName);

        if (!Directory.Exists(configDir))
        {
            // 实例删除后仍可能收到延迟的保存请求，避免重建只含配置的版本目录。
            if (!Directory.Exists(config.VersionPath)) return;
            Directory.CreateDirectory(configDir);
        }

        // isSave: false 让构造阶段的 Load 只准备内存对象；
        // 否则构造时就会先写一份没有 info 的默认配置（DefaultIgnoreCondition=WhenWritingNull
        // 会把 null 的 info 整个丢掉），主线程之外的读取方一旦抢在这中间读盘就会 NRE。
        var cfg = new ConfigEntity<VersionConfig>(configJsonPath, false) { Data = config };
        cfg.IsSave = true;
        cfg.Save();
    }

    public static GameFolderType GetVersionRootFolderType(VersionConfig? config)
    {
        if (config == null || string.IsNullOrEmpty(config.VersionPath)) return GameFolderType.Other;

        var versionPath = ResolveGamePath(config.VersionPath);
        var gameFolder = GlobalModel.Config.Data.GameFolders.Find(x =>
        {
            var folderPath = NormalizeGamePath(x.GameFolderPath);
            if (folderPath == null) return false;
            if (!Path.EndsInDirectorySeparator(folderPath)) folderPath += Path.DirectorySeparatorChar;
            return versionPath.StartsWith(folderPath, GamePathComparison);
        });

        return gameFolder?.GameFolderType ?? GameFolderType.Other;
    }
}