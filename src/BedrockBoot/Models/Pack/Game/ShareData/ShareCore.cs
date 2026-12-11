using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Config;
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

    #region Static

    public static bool IsEnableShareData(string gameRootFolder)
    {
        var configFile = Path.Combine(gameRootFolder, "config", "BedrockBoot2", "config.json");
        var conf = new ConfigEntity<GameFolderConfig>(configFile);
        return conf.Data.IsEnableShareData;
    }

    #endregion

    #endregion
}