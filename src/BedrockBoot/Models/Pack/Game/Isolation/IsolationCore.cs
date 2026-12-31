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
using System.IO;
using System.Linq;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Enum.Config;
using BedrockLauncher.Core;
using Round.SDK.Enum;
using Round.SDK.Helper.IO;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Models.Pack.Game.Isolation;

public class IsolationCore
{
    public IsolationCore(VersionConfig versionConfig)
    {
        VersionConfig = versionConfig;
        var gameFolderType = GameInfoHelper.GetVersionRootFolderType(VersionConfig);
    }

    public VersionConfig VersionConfig { get; set; }

    private void CreateSymbolLink(string source, string target)
    {
        SafeSymbolicLinkCreator.Create(source, target, true);
    }

    #region 静态方法

    public static string GetRealPath(VersionConfig versionConfig)
    {
        if (versionConfig.Config.IsVersionIsolated)
        {
            var realConfig = versionConfig.Config.IsolatedConfig.IsolatedType == ConfigType.Public
                ? GlobalModel.Config.Data.PublicGameConfig
                : versionConfig.Config.IsolatedConfig.InstanceFolderConfig;

            if ((int)realConfig.PublicDataFolderType >= 5)
            {
                return realConfig.PublicSelectFolder;
            }
            else
            {
                return realConfig.PublicDataFolderType switch
                {
                    GamePublicDataFolderType.Instance => Path.Combine(versionConfig.VersionPath,"config","BedrockBoot2","isolation"),
                    GamePublicDataFolderType.ProcessFolder => Path.Combine(versionConfig.VersionPath,
                        versionConfig.Info.VersionType == MinecraftGameTypeVersion.Release
                            ? "Minecraft Bedrock"
                            : "Minecraft Bedrock Preview"),
                    GamePublicDataFolderType.GameRootFolder => Path.Combine(versionConfig.VersionsRootPath,"bedrock_public"),
                    GamePublicDataFolderType.LauncherPublicFolder => PathsList.GamePublicRootPath,
                    GamePublicDataFolderType.OriginalGameCatalog => GetInstanceConfigRootPath(versionConfig)
                };
            }
        }

#if LINUX || OSX
        return Path.Combine(PathsList.ProtonPath, "game_prefix", "pfx", "drive_c", "users", "steamuser", "AppData",
            "Roaming", versionConfig.Info.VersionType == BedrockLauncher.Core.MinecraftGameTypeVersion.Release
                ? "Minecraft Bedrock"
                : "Minecraft Bedrock Preview");
#endif
        return GetInstanceConfigRootPath(versionConfig);
    }

    public static string GetInstanceConfigRootPath(VersionConfig versionConfig)
    {
        if (versionConfig.Info.BuildType == MinecraftBuildTypeVersion.UWP)
        {
            var dirName = versionConfig.Info.VersionType == MinecraftGameTypeVersion.Release
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @"AppData\Local\Packages\Microsoft.MinecraftUWP_8wekyb3d8bbwe"
                )
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @"AppData\Local\Packages\Microsoft.MinecraftWindowsBeta_8wekyb3d8bbwe"
                );
            return dirName;
        }

        if (versionConfig.Info.BuildType == MinecraftBuildTypeVersion.GDK)
        {
            var dirName = versionConfig.Info.VersionType == MinecraftGameTypeVersion.Release
                ? "Minecraft Bedrock"
                : "Minecraft Bedrock Preview";

#if LINUX || OSX
            return Path.Combine(PathsList.ProtonPath, "game_prefix", "pfx", "drive_c", "users", "steamuser", "AppData",
                "Roaming", dirName);
#elif OSX
            return Path.Combine(BedrockBoot.MacOS.Models.Runtime.MacrockPaths.PrefixDir,
                "drive_c", "users", Environment.UserName, "AppData", "Roaming", dirName);
#else
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                dirName
            );
#endif
        }

        throw new NotSupportedException(string.Format(I18nManager.Instance["Pack.Isolation.UnsupportedBuildType"], versionConfig.Info.BuildType));
    }

    public static string GetInstanceFolderPath(VersionConfig versionConfig,
        InstanceFolderType folderType = InstanceFolderType.RootFolder,
        string user = "Shared")
    {
        return folderType switch
        {
            InstanceFolderType.RootFolder => GetRealPath(versionConfig),
            InstanceFolderType.ResourcePackFolder => GetInstanceFolderPath(versionConfig, "resource_packs", user),
            InstanceFolderType.BehaviorPackFolder => GetInstanceFolderPath(versionConfig, "behavior_packs", user),
            InstanceFolderType.ArchiveFolder => GetInstanceFolderPath(versionConfig, "minecraftWorlds", user),
            InstanceFolderType.OptionFolder => GetInstanceFolderPath(versionConfig, "minecraftpe", user),
            InstanceFolderType.SkinPackFolder => GetInstanceFolderPath(versionConfig, "skin_packs", user),
            InstanceFolderType.WorldTemplateFolder => GetInstanceFolderPath(versionConfig, "world_templates", user),
            InstanceFolderType.UserFolder => versionConfig.Info.BuildType == MinecraftBuildTypeVersion.UWP
                ? string.Empty
                : GetUsersRoot(versionConfig),
            InstanceFolderType.ScreenshotFolder => GetInstanceFolderPath(versionConfig, "Screenshots", user),
            InstanceFolderType.DevelopBehaviorPackFolder => GetInstanceFolderPath(versionConfig,"development_behavior_packs",user),
            InstanceFolderType.DevelopResourcePackFolder => GetInstanceFolderPath(versionConfig,"development_resource_packs",user),
            InstanceFolderType.DevelopSkinPackFolder => GetInstanceFolderPath(versionConfig,"development_skin_packs",user),
            _ => string.Empty
        };
    }

    public static List<string> GetAllUserFolderPaths(VersionConfig versionConfig,
        InstanceFolderType folderType = InstanceFolderType.RootFolder)
    {
        Console.WriteLine(@"获取实例所有用户的目标文件夹路径，folderType: {0}", folderType);
        
        var users = GetInstanceUsers(versionConfig);
        return users.Select(x => GetInstanceFolderPath(versionConfig, folderType, x)).ToList();
    }

    public static List<string> GetInstanceUsers(VersionConfig versionConfig)
    {
        Console.WriteLine(@"获取实例所有用户");
        if (versionConfig.Info.BuildType == MinecraftBuildTypeVersion.UWP)
            return new List<string> { "Shared" };

        var userFolder = GetInstanceFolderPath(versionConfig, InstanceFolderType.UserFolder);
        if (Directory.Exists(userFolder))
            return Directory.GetDirectories(userFolder).Select(Path.GetFileName).ToList();

        return new List<string> { "Shared" };
    }

    private static string GetUsersRoot(VersionConfig versionConfig)
    {
        var root = GetRealPath(versionConfig);
        var users = Path.Combine(root, "Users");
        // 预览版的数据根已由 GetRealPath 区分。兼容旧版启动器多拼了一层的目录。
        if (versionConfig.Info.VersionType is MinecraftGameTypeVersion.Preview or MinecraftGameTypeVersion.Beta &&
            !Directory.Exists(users))
        {
            var legacy = Path.Combine(root, " Preview", "Users");
            if (Directory.Exists(legacy)) return legacy;
        }
        return users;
    }

    internal static IEnumerable<string> ExternalStorageFolders(VersionConfig versionConfig)
    {
        var root = GetRealPath(versionConfig);
        var relative = Path.GetRelativePath(versionConfig.VersionPath!, root);
        if (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            yield break;

        if (!CacheFiles.IsPlainDirectory(root)) yield break;
        foreach (var content in StorageContentFolders(versionConfig, root))
        {
            yield return Path.Combine(content, "minecraftWorlds");
            yield return Path.Combine(content, "Screenshots");
            yield return Path.Combine(content, "resource_packs");
            yield return Path.Combine(content, "development_resource_packs");
            yield return Path.Combine(content, "behavior_packs");
            yield return Path.Combine(content, "development_behavior_packs");
        }
    }

    private static IEnumerable<string> StorageContentFolders(VersionConfig config, string root)
    {
        if (config.Info.BuildType == MinecraftBuildTypeVersion.UWP)
        {
            yield return Path.Combine(root, "LocalState", "games", "com.mojang");
            yield break;
        }

        var users = Path.Combine(root, "Users");
        var userRoots = config.Info.VersionType is MinecraftGameTypeVersion.Preview or MinecraftGameTypeVersion.Beta
            ? new[] { users, Path.Combine(root, " Preview", "Users") }
            : new[] { users };
        foreach (var userRoot in userRoots)
        {
            if (!CacheFiles.IsPlainDirectory(userRoot)) continue;
            foreach (var profile in Directory.EnumerateDirectories(userRoot))
                yield return Path.Combine(profile, "games", "com.mojang");
        }
    }

    // 只解析路径，不创建目录；导出和安装预检不能修改玩家目录。
    internal static string GetMojangFolder(VersionConfig versionConfig, string user) => versionConfig.Info.BuildType switch
    {
        MinecraftBuildTypeVersion.UWP => Path.Combine(GetRealPath(versionConfig), "LocalState", "games", "com.mojang"),
        MinecraftBuildTypeVersion.GDK => Path.Combine(GetUsersRoot(versionConfig), user, "games", "com.mojang"),
        _ => throw new NotSupportedException(string.Format(I18nManager.Instance["Pack.Isolation.UnsupportedBuildType"], versionConfig.Info.BuildType))
    };

    private static string GetInstanceFolderPath(VersionConfig versionConfig, string folder, string user = "Shared")
    {
        var dir = Path.Combine(GetMojangFolder(versionConfig, user), folder);
        if (versionConfig.Info.BuildType == MinecraftBuildTypeVersion.GDK && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        return dir;
    }

    #endregion
}