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
    
        var files = Directory.GetFiles(dataFolder, "*", SearchOption.AllDirectories);
        var resultBag = new ConcurrentBag<InstanceDataFileInfo>();

        Parallel.ForEach(files, file =>
        {
            var hash = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
        
            resultBag.Add(new InstanceDataFileInfo()
            {
                FileName = Path.GetRelativePath(dataFolder, file).Replace("\\", "/"),
                Hash = hash
            });
        });

        return resultBag.OrderBy(x => x.FileName).ToList();
    }

    public bool BuildInstanceIndexData(VersionConfig instance)
    {
        if (instance.Info.BuildType == MinecraftBuildTypeVersion.UWP) return false;
        
        var config = new ConfigEntity<List<InstanceDataFileInfo>?>(Path.Combine(instance.VersionPath!, "config",
            "BedrockBoot2", "assets_index.json"));
        config.Data = GenerateDataHashIndex(instance);
        config.Save();
        return true;
    }
    

    public bool BuildAllInstanceIndexData()
    {
        var versions = GameInfoHelper.GetVersionConfigs(_gameRootFolder);
    
        Parallel.ForEach(versions, version =>
        {
            Console.WriteLine("Building data hash index for instance: " + version.VersionPath);
            BuildInstanceIndexData(version);
            Console.WriteLine("Data hash index built for instance: " + version.VersionPath);
        });

        return true;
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

    #endregion
}