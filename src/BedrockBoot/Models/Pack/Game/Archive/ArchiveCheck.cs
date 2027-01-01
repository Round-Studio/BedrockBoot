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
using BedrockBoot.Standard.Entity.Game.Pack.Archive;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockLauncher.Core;
using Round.SDK.Helper;

namespace BedrockBoot.Models.Pack.Game.Archive;

public class ArchiveCheck
{
    public ArchiveCheck(VersionConfig versionConfig)
    {
        VersionConfig = versionConfig;
    }

    public VersionConfig VersionConfig { get; set; }

    public static ArchiveInfo? GetInfo(string save, string? gameFolder = null)
    {
        Console.WriteLine($@"读取存档：{save}");
        
        var file = Directory.EnumerateFiles(save, "level.dat", SearchOption.AllDirectories)
            .FirstOrDefault();
    
        save = Path.GetDirectoryName(file) ?? save;
        
        if (!File.Exists(Path.Combine(save, "levelname.txt")))
            return null;

        var name = File.ReadAllText(Path.Combine(save, "levelname.txt"));

        var icon = Path.Combine(save, "world_icon.jpeg");
        var isProject = false;

        if (Directory.Exists(Path.Combine(save, "editor")))
            isProject = true;

        return new ArchiveInfo
        {
            Name = name,
            Path = Path.Combine(save),
            IconPath = File.Exists(icon) ? icon : "",
            IsProject = isProject,
            VersionInfo = (gameFolder != null ? GameInfoHelper.GetVersionConfig(gameFolder) : null)!
        };
    }

    public static void EnsureLevelData(ArchiveInfo info)
    {
        if (info == null || string.IsNullOrEmpty(info.Path) || info.LevelWorldData != null) return;
        info.LevelWorldData = new ArchiveSerializer(info.Path).Parser();
    }

    public List<ArchiveInfo> CheckUser(string user)
    {
        var result = new List<ArchiveInfo>();
        if (VersionConfig == null) throw new NullReferenceException(I18nManager.Instance["Pack.Archive.NullConfig"]);

        var paths = GetInstanceWorldPackPath();
        if (!paths.TryGetValue(user, out var folder) || !Directory.Exists(folder)) return result;

        Directory.GetDirectories(folder).ToList().ForEach(save =>
        {
            var info = GetInfo(save, VersionConfig.VersionPath);
            if (info != null)
            {
                var uuidUpdate = info.Uuid;
                result.Add(info);
            }
        });

        return result;
    }

    public ArchiveManifest Check()
    {
        if (VersionConfig == null)
            throw new NullReferenceException(I18nManager.Instance["Pack.Archive.NullConfig"]);

        var path = GetInstanceWorldPackPath();
        var result = new ArchiveManifest();

        path.ToList().ForEach(us =>
        {
            var acts = new List<ArchiveInfo>();
            if (Directory.Exists(us.Value))
            {
                var saves = Directory.GetDirectories(us.Value).ToList();
                saves.ForEach(save =>
                {
                    var info = GetInfo(save, VersionConfig.VersionPath);
                    if (info != null)
                    {
                        acts.Add(info);
                        var uuidUpdate = info.Uuid;
                    }
                });
            }

            result.Manifest.Add(us.Key, acts);
        });

        return result;
    }

    public void ImportWorldPack(string pack, string user = "Shared") => TryImportWorldPack(pack);

    internal bool TryImportWorldPack(string pack, string? extractionRoot = null)
    {
        if (!pack.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException(pack);

        var paths = GetInstanceWorldPackPath().ToList();
        var imported = false;
        foreach (var path in paths)
        {
            // GDK版本：跳过所有Shared用户的导入
            if (VersionConfig.Info.BuildType == MinecraftBuildTypeVersion.GDK &&
                path.Key == "Shared")
                continue;

            if (!Directory.Exists(path.Value)) Directory.CreateDirectory(path.Value);

            var worldPath = Path.Combine(extractionRoot ?? PathsList.TempPath,
                $"world_{Guid.NewGuid().ToString().Replace("-", "").Substring(0, 12)}");
            ZipHelper.ExtractZipFile(pack, worldPath);

            var levelFile = Directory.EnumerateFiles(worldPath, "level.dat", SearchOption.AllDirectories).FirstOrDefault();
            if (levelFile == null) return false;
            worldPath = Path.GetDirectoryName(levelFile)!;
            CopyDirectory(worldPath, Path.Combine(path.Value, Path.GetFileName(worldPath)));
            imported = true;
        }
        if (imported) _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(VersionConfig.VersionPath);
        return imported;
    }
    
    private void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (string filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(sourceDir, filePath);
            string destFilePath = Path.Combine(destDir, relativePath);
        
            Directory.CreateDirectory(Path.GetDirectoryName(destFilePath));
            File.Copy(filePath, destFilePath, true);
        }
    }

    public Dictionary<string, string> GetInstanceWorldPackPath()
    {
        var result = new Dictionary<string, string>();
        if (VersionConfig.Info.BuildType == MinecraftBuildTypeVersion.UWP)
            result.Add("Shared",
                IsolationCore.GetInstanceFolderPath(VersionConfig, InstanceFolderType.ArchiveFolder));
        else if (VersionConfig.Info.BuildType == MinecraftBuildTypeVersion.GDK)
            IsolationCore.GetInstanceUsers(VersionConfig).ForEach(user =>
            {
                result.Add(user,
                    IsolationCore.GetInstanceFolderPath(VersionConfig, InstanceFolderType.ArchiveFolder, user));
            });

        return result;
    }
}