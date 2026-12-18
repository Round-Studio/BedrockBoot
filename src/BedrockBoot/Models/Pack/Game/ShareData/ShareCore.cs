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
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Config;
using BedrockBoot.Standard.Entity.Info.Data;
using BedrockLauncher.Core;
using PeNet;
using Round.SDK.Entity;

namespace BedrockBoot.Models.Pack.Game.ShareData;

public class ShareCore
{
    private readonly string _gameRootFolder;

    public ShareCore(string gameRootFolder)
    {
        _gameRootFolder = gameRootFolder;
    }
    
    #region Public

    public List<InstanceDataFileInfo>? GenerateDataHashIndex(VersionConfig instance)
    {
        if (instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return null;
    
        var folder = instance.VersionPath;
        var dataFolder = Path.Combine(folder, "data");
        if (!Directory.Exists(dataFolder)) return null;

        return BuildFileIndex(dataFolder, null);
    }

    public bool BuildInstanceIndexData(VersionConfig instance)
    {
        if (instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return false;
        
        var data = GenerateDataHashIndex(instance);
        
        var config = new ConfigEntity<List<InstanceDataFileInfo>?>(Path.Combine(instance.VersionPath!, "config",
            "BedrockBoot2", "assets_index.json"));
        config.Data = data;
        config.Save();

        config = new ConfigEntity<List<InstanceDataFileInfo>?>(Path.Combine(_gameRootFolder, "bedrock_assets", "indexes",
            $"{instance.VersionHash}.json"));
        config.Data = data;
        config.Save();
        return true;
    }


    public bool BuildAllInstanceIndexData()
    {
        var versions = GameInfoHelper.GetVersionConfigs(_gameRootFolder);

        Parallel.ForEach(versions, version =>
        {
            if(version.Info.BuildType == MinecraftBuildTypeVersion.UWP) return;
            Console.WriteLine("Building data hash index for instance: " + version.VersionPath);
            BuildInstanceIndexData(version);
            Console.WriteLine("Data hash index built for instance: " + version.VersionPath);
        });

        return true;
    }

    public void ProcessAllInstance()
    {
        BuildAllInstanceIndexData();
        var assetsFolder = Path.Combine(_gameRootFolder, "bedrock_assets");
        var objectFolder = Path.Combine(assetsFolder, "objects");

        GameInfoHelper.GetVersionConfigs(_gameRootFolder).ForEach(version =>
        {
            if(version.Info.BuildType == MinecraftBuildTypeVersion.UWP) return;

            var dataFolder = Path.Combine(version.VersionPath, $"data");
            var config = new ConfigEntity<List<InstanceDataFileInfo>?>(Path.Combine(version.VersionPath!, "config",
                "BedrockBoot2", "assets_index.json"), false);

            config.Data.ForEach(file =>
            {
                var hashPath = Path.Combine(objectFolder, file.Hash[0..2], file.Hash);
                if (!File.Exists(hashPath))
                {
                    var sourcePath = Path.Combine(dataFolder, file.FileName);

                    if (File.Exists(sourcePath))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(hashPath)!);
                        File.Copy(sourcePath, hashPath, overwrite: false);
                    }
                    else
                    {
                        Console.WriteLine($"Source file missing: {sourcePath}");
                    }
                }
            });
        });

        var configFile = Path.Combine(_gameRootFolder, "config", "BedrockBoot2", "config.json");
        var conf = new ConfigEntity<GameFolderConfig>(configFile);
        conf.Data.IsEnableShareData = true;
        conf.Save();
    }

    /// <summary>
    /// 构建 data 目录的资源引索，并把资源文件迁移到公共对象库，迁移完成后删除原文件。
    /// 游戏目录的 indexes 下已有该实例版本 hash 对应的引索时跳过哈希计算，直接按保存的引索迁移
    /// </summary>
    /// <param name="instance">实例</param>
    /// <param name="progress">进度回调，0~1（需要计算哈希时前半为哈希计算，后半为文件迁移）</param>
    public bool MigrateInstanceToShareData(VersionConfig instance, Action<double>? progress = null)
    {
        if (instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return false;

        var dataFolder = Path.Combine(instance.VersionPath!, "data");
        if (!Directory.Exists(dataFolder)) return false;

        var savedIndex = LoadIndex(GetVersionIndexPath(instance))?.Data;
        List<InstanceDataFileInfo> data;

        if (savedIndex is { Count: > 0 })
        {
            if (savedIndex.Count<=0)
            {
                data = BuildFileIndex(dataFolder, p => progress?.Invoke(0.5 * p));
                MigrateFiles(data, dataFolder, p => progress?.Invoke(0.5 + 0.5 * p));
                SaveIndex(GetVersionIndexPath(instance), data);
            }
            else
            {
                data = savedIndex;
                MigrateFiles(data, dataFolder, progress);
            }
        }
        else
        {
            data = BuildFileIndex(dataFolder, p => progress?.Invoke(0.5 * p));
            MigrateFiles(data, dataFolder, p => progress?.Invoke(0.5 + 0.5 * p));
            SaveIndex(GetVersionIndexPath(instance), data);
        }

        SaveInstanceIndex(instance, data);
        progress?.Invoke(1);
        return true;
    }

    /// <summary>
    /// 根据资源引索，从公共对象库把资源文件还原回 data 目录，并删除实例内的引索。
    /// 实例内引索与游戏目录 indexes 下对应版本 hash 的引索不一致时，以 indexes 下的为准
    /// </summary>
    /// <param name="instance">实例</param>
    /// <param name="progress">进度回调，0~1</param>
    public bool RestoreInstanceFromShareData(VersionConfig instance, Action<double>? progress = null)
    {
        if (instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return false;

        var data = LoadInstanceIndex(instance)?.Data;
        if (data is not { Count: > 0 }) data = LoadIndex(GetVersionIndexPath(instance))?.Data;
        if (data is not { Count: > 0 }) return false;

        var savedIndex = LoadIndex(GetVersionIndexPath(instance))?.Data;
        if (savedIndex is { Count: > 0 } && !IsSameIndex(data, savedIndex))
        {
            Console.WriteLine($@"Instance index differs from saved index, using saved index: {instance.VersionPath}");
            data = savedIndex;
        }

        var dataFolder = Path.Combine(instance.VersionPath!, "data");
        var objectFolder = Path.Combine(_gameRootFolder, "bedrock_assets", "objects");
        var restored = 0;

        Parallel.ForEach(data, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, file =>
        {
            if (file.FileName == null || file.Hash == null) return;

            var targetPath = Path.GetFullPath(Path.Combine(dataFolder, file.FileName));
            if (!targetPath.StartsWith(Path.GetFullPath(dataFolder) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"Invalid file name in index: {file.FileName}");
                return;
            }

            var hashPath = Path.Combine(objectFolder, file.Hash[..2], file.Hash);
            if (!File.Exists(hashPath))
            {
                Console.WriteLine($"Object file missing: {hashPath}");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(hashPath, targetPath, overwrite: true);

            progress?.Invoke((double)Interlocked.Increment(ref restored) / Math.Max(data.Count, 1));
        });

        File.Delete(Path.Combine(instance.VersionPath!, "config", "BedrockBoot2", "assets_index.json"));
        progress?.Invoke(1);
        return true;
    }

    /// <summary>
    /// 遍历目录下所有实例，构建资源引索并迁移资源文件，全部完成后开启资源共享
    /// </summary>
    /// <param name="progress">进度回调，0~1</param>
    /// <param name="status">状态回调（当前处理的实例名），工作线程触发</param>
    /// <returns>所有实例都成功返回 true，失败的实例名写入 failedInstances</returns>
    public bool MigrateAllInstanceToShareData(Action<double>? progress = null, Action<string>? status = null,
        List<string>? failedInstances = null)
    {
        var ok = ForEachInstance(MigrateInstanceToShareData, progress, status, failedInstances);

        SetEnableShareData(true);
        progress?.Invoke(1);
        return ok;
    }

    /// <summary>
    /// 遍历目录下所有实例，根据资源引索还原资源文件，全部完成后关闭资源共享
    /// </summary>
    /// <param name="progress">进度回调，0~1</param>
    /// <param name="status">状态回调（当前处理的实例名），工作线程触发</param>
    /// <returns>所有实例都成功返回 true，失败的实例名写入 failedInstances</returns>
    public bool RestoreAllInstanceFromShareData(Action<double>? progress = null, Action<string>? status = null,
        List<string>? failedInstances = null)
    {
        var ok = ForEachInstance(RestoreInstanceFromShareData, progress, status, failedInstances);

        SetEnableShareData(false);
        progress?.Invoke(1);
        return ok;
    }

    #region Static

    public static bool IsEnableShareData(string gameRootFolder)
    {
        var configFile = Path.Combine(gameRootFolder, "config", "BedrockBoot2", "config.json");
        var conf = new ConfigEntity<GameFolderConfig>(configFile);
        return conf.Data.IsEnableShareData;
    }

    #endregion

    #endregion

    #region Private

    private static InstanceDataFileInfo GetFileInfo(string file, string dataFolder)
    {
        return new InstanceDataFileInfo()
        {
            FileName = Path.GetRelativePath(dataFolder, file).Replace("\\", "/"),
            Hash = GetFileHash(file)
        };
    }

    /// <summary>
    ///     多线程扫描 data 目录并计算哈希：顶层子目录各占一个扫描任务，扫描结果再按核数并行算哈希
    /// </summary>
    /// <param name="dataFolder">data 目录</param>
    /// <param name="progress">进度回调，0~1（扫描完成后才开始推进）</param>
    private static List<InstanceDataFileInfo> BuildFileIndex(string dataFolder, Action<double>? progress)
    {
        var files = new ConcurrentBag<string>();

        // 先并行枚举拿文件总数，进度条才有准确的分母；枚举只碰目录项，第二遍读文件时已进系统缓存
        Parallel.ForEach(Directory.GetFileSystemEntries(dataFolder),
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, entry =>
            {
                if (File.Exists(entry))
                {
                    files.Add(entry);
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(entry, "*",
                             new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    files.Add(file);
            });

        var resultBag = new ConcurrentBag<InstanceDataFileInfo>();
        var hashed = 0;

        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, file =>
        {
            resultBag.Add(GetFileInfo(file, dataFolder));
            progress?.Invoke((double)Interlocked.Increment(ref hashed) / Math.Max(files.Count, 1));
        });

        return resultBag.OrderBy(x => x.FileName).ToList();
    }

    private string GetVersionIndexPath(VersionConfig instance) =>
        Path.Combine(_gameRootFolder, "bedrock_assets", "indexes", $"{instance.VersionHash}.json");

    private void MigrateFiles(List<InstanceDataFileInfo> data, string dataFolder, Action<double>? progress)
    {
        var objectFolder = Path.Combine(_gameRootFolder, "bedrock_assets", "objects");
        var moved = 0;

        // 迁移/还原基本是 IO 等待，按核数并行
        Parallel.ForEach(data, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, file =>
        {
            var sourcePath = Path.Combine(dataFolder, file.FileName!);
            var hashPath = Path.Combine(objectFolder, file.Hash![0..2], file.Hash);

            if (File.Exists(sourcePath))
            {
                if (File.Exists(hashPath))
                {
                    // 对象库已有同哈希文件，原文件直接丢弃
                    File.Delete(sourcePath);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(hashPath)!);
                    File.Move(sourcePath, hashPath);
                }
            }

            progress?.Invoke((double)Interlocked.Increment(ref moved) / Math.Max(data.Count, 1));
        });
    }

    private static bool IsSameIndex(List<InstanceDataFileInfo> a, List<InstanceDataFileInfo> b)
    {
        return a.Count == b.Count && !a.Where((x, i) =>
            x.FileName != b[i].FileName || x.Hash != b[i].Hash).Any();
    }

    private static ConfigEntity<List<InstanceDataFileInfo>?> LoadIndex(string path) => new(path);

    private static void SaveIndex(string path, List<InstanceDataFileInfo> data)
    {
        var config = LoadIndex(path);
        config.Data = data;
        config.Save();
    }

    private bool ForEachInstance(Func<VersionConfig, Action<double>?, bool> action, Action<double>? progress,
        Action<string>? status, List<string>? failedInstances)
    {
        var versions = GameInfoHelper.GetVersionConfigs(_gameRootFolder)
            .Where(x => x.Info.BuildType != MinecraftBuildTypeVersion.UWP).ToList();
        var total = Math.Max(versions.Count, 1);
        var ok = true;

        for (var i = 0; i < versions.Count; i++)
        {
            var version = versions[i];
            var offset = (double)i / total;
            status?.Invoke(version.Info.VersionName);

            try
            {
                if (!action(version, p => progress?.Invoke(offset + p / Math.Max(versions.Count, 1))))
                    failedInstances?.Add(version.Info.VersionName);
            }
            catch (Exception e)
            {
                ok = false;
                failedInstances?.Add(version.Info.VersionName);
                Console.WriteLine($@"Share data failed for instance {version.VersionPath}: {e}");
            }
        }

        return ok;
    }

    private void SetEnableShareData(bool enable)
    {
        var conf = new ConfigEntity<GameFolderConfig>(Path.Combine(_gameRootFolder, "config", "BedrockBoot2", "config.json"));
        conf.Data.IsEnableShareData = enable;
        conf.Save();
    }

    private static ConfigEntity<List<InstanceDataFileInfo>?> LoadInstanceIndex(VersionConfig instance) =>
        LoadIndex(Path.Combine(instance.VersionPath!, "config", "BedrockBoot2", "assets_index.json"));

    private static void SaveInstanceIndex(VersionConfig instance, List<InstanceDataFileInfo> data) =>
        SaveIndex(Path.Combine(instance.VersionPath!, "config", "BedrockBoot2", "assets_index.json"), data);

    private static string GetFileHash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA1.HashData(stream)).ToLowerInvariant();
    }

    #endregion
}