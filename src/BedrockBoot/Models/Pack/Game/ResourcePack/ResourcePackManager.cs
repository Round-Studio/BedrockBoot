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
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Models.Pack.Game.Isolation;

namespace BedrockBoot.Models.Pack.Game.ResourcePack;

public class ResourcePackManager
{
    public ResourcePackManager(VersionConfig versionConfig)
    {
        VersionConfig = versionConfig;
        Packs = new List<ResourcePackManifest>();
    }

    public VersionConfig VersionConfig { get; set; }
    public List<ResourcePackManifest> Packs { get; private set; }

    private List<string> GetManifests(string dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            return new List<string>();

        return Directory.GetFiles(dir, "manifest.json", SearchOption.AllDirectories).ToList();
    }

    public List<ResourcePackManifest> GetAllPack(string user = "Shared")
    {
        var files = new List<string>();
        var result = new List<ResourcePackManifest>();

        // 获取资源包目录
        var resourcePackDir =
            IsolationCore.GetInstanceFolderPath(VersionConfig, InstanceFolderType.ResourcePackFolder, user);
        if (!string.IsNullOrEmpty(resourcePackDir) && Directory.Exists(resourcePackDir))
            Directory.GetDirectories(resourcePackDir).ToList()
                .ForEach(dir => { files.AddRange(GetManifests(dir)); });

        // 获取行为包目录
        var behaviorPackDir =
            IsolationCore.GetInstanceFolderPath(VersionConfig, InstanceFolderType.BehaviorPackFolder, user);
        if (!string.IsNullOrEmpty(behaviorPackDir) && Directory.Exists(behaviorPackDir))
            Directory.GetDirectories(behaviorPackDir).ToList()
                .ForEach(dir => { files.AddRange(GetManifests(dir)); });

        // 获取皮肤包目录
        var skinPackDir = IsolationCore.GetInstanceFolderPath(VersionConfig, InstanceFolderType.SkinPackFolder, user);
        if (!string.IsNullOrEmpty(skinPackDir) && Directory.Exists(skinPackDir))
            Directory.GetDirectories(skinPackDir).ToList()
                .ForEach(dir => { files.AddRange(GetManifests(dir)); });

        // 获取世界模板包目录
        var templatePackDir =
            IsolationCore.GetInstanceFolderPath(VersionConfig, InstanceFolderType.WorldTemplateFolder, user);
        if (!string.IsNullOrEmpty(templatePackDir) && Directory.Exists(templatePackDir))
            Directory.GetDirectories(templatePackDir).ToList()
                .ForEach(dir => { files.AddRange(GetManifests(dir)); });

        files.ForEach(file =>
        {
            try
            {
                var manifest = ResourcePackAnalysis.GetPackManifest(file);
                if (manifest != null)
                    // 确保Header不为空
                    if (manifest.Header != null && !string.IsNullOrEmpty(manifest.Header.Uuid))
                        result.Add(manifest);
            }
            catch (Exception ex)
            {
                // 记录错误但继续处理其他文件
                Console.WriteLine($@"Error processing manifest {file}: {ex.Message}");
            }
        });

        Packs = result;
        return result;
    }

    public static void CopyDirectory(string sourceDir, string destinationDir, bool recursive = true)
    {
        var dir = new DirectoryInfo(sourceDir);
        if (!dir.Exists)
            throw new DirectoryNotFoundException(string.Format(I18nManager.Instance["Pack.ResourcePack.SourceDirNotFound"], dir.FullName));

        Directory.CreateDirectory(destinationDir);
        foreach (var file in dir.GetFiles())
        {
            var targetFilePath = Path.Combine(destinationDir, file.Name);
            file.CopyTo(targetFilePath, true);
        }

        // 如果需要递归复制子目录
        if (recursive)
            foreach (var subDir in dir.GetDirectories())
            {
                var newDestinationDir = Path.Combine(destinationDir, subDir.Name);
                CopyDirectory(subDir.FullName, newDestinationDir);
            }
    }

    public void AddRangePacks(List<string> files, string user = "Shared") => TryAddRangePacks(files, user);

    internal bool TryAddRangePacks(List<string> files, string user = "Shared", string? extractionRoot = null)
    {
        if (files == null || files.Count == 0) return false;

        var ids = new HashSet<string>(Packs.Where(p => p?.Header != null).Select(p => p.Header.Uuid)
            .Where(id => !string.IsNullOrEmpty(id)));
        var installed = true;
        var originalCount = ids.Count;
        foreach (var file in files)
        {
            try
            {
                var analysis = new ResourcePackAnalysis(file, extractionRoot);
                var manifests = analysis.GetPackManifests();
                if (manifests.Count == 0)
                {
                    installed = false;
                    continue;
                }

                analysis.ExtractToTemp();
                foreach (var pack in manifests)
                {
                    var id = pack?.Header?.Uuid;
                    if (id != null && ids.Contains(id)) continue;
                    if (string.IsNullOrEmpty(id) || !CopyPack(pack!, user))
                        installed = false;
                    else
                        ids.Add(id);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"Error adding pack from {file}: {ex.Message}");
                installed = false;
            }
        }

        GetAllPack();
        if (ids.Count > originalCount) _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(VersionConfig.VersionPath);
        return installed;
    }

    private bool CopyPack(ResourcePackManifest pack, string user)
    {
        InstanceFolderType? folder = pack.PackType switch
        {
            ResourcePackType.Resource => InstanceFolderType.ResourcePackFolder,
            ResourcePackType.Behavior => InstanceFolderType.BehaviorPackFolder,
            ResourcePackType.Skin => InstanceFolderType.SkinPackFolder,
            ResourcePackType.WorldTemplate => InstanceFolderType.WorldTemplateFolder,
            _ => null
        };
        if (folder == null || !Directory.Exists(pack.PackRootPath)) return false;

        var target = IsolationCore.GetInstanceFolderPath(VersionConfig, folder.Value, user);
        if (string.IsNullOrEmpty(target)) return false;
        CopyDirectory(pack.PackRootPath, Path.Combine(target, Path.GetFileName(pack.PackRootPath)));
        return true;
    }
}