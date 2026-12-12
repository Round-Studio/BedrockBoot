using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using OnePointUI.Avalonia.Base.Entry;
using GlobalModel = BedrockBoot.Models.Global.GlobalModel;
using CoreGlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Models.Helper;

internal static class GameFolderHelper
{
    internal static string LauncherDirectoryName => I18nManager.Instance["Setup.Import.Current.Name"];

    internal static string GetDisplayName(GameFolderInfo folder) =>
        GameInfoHelper.IsLauncherDirectoryEntry(folder.GameFolderPath) ? LauncherDirectoryName : folder.GameFolderName;

    internal static string GetDisplayPath(GameFolderInfo folder) =>
        GameInfoHelper.IsLauncherDirectoryEntry(folder.GameFolderPath)
            ? GameInfoHelper.ResolveGamePath(folder.GameFolderPath)
            : folder.GameFolderPath;

    internal static string GetDisplayLabel(GameFolderInfo folder) =>
        $"{GetDisplayName(folder)} - {GetDisplayPath(folder)}";

    internal static bool TryRegister(GameFolderInfo folder)
    {
        if (GameInfoHelper.IsGameFolderRegistered(folder.GameFolderPath))
        {
            ShowDuplicate();
            return false;
        }

        var config = CoreGlobalModel.Config;
        config.Data.GameFolders ??= [];
        config.Data.GameFolders.Add(folder);
        config.Save();
        return true;
    }

    internal static void ShowDuplicate() =>
        ShowNotice("GameFolder.Notice.Duplicate", NoticeType.Warning);

    internal static void ShowAdded(GameFolderInfo folder) =>
        ShowNotice("GameFolder.Notice.Added", NoticeType.Success, GetDisplayName(folder));

    internal static async Task ShowBoundAsync(GameFolderInfo folder)
    {
        var games = await ScanAsync(folder);
        ShowBound(folder, games?.Count);
    }

    internal static void ShowBound(GameFolderInfo folder, int? count)
    {
        if (!CoreGlobalModel.Config.Data.GameFolders.Contains(folder)) return;

        if (count is int gameCount)
            GlobalModel.MainWindow?.Notice.AddNotice(CreateBoundNotice(folder, gameCount));
        else
            ShowNotice("GameFolder.Notice.BoundScanFailed", NoticeType.Warning, GetDisplayName(folder));
    }

    private static NoticeInfo CreateBoundNotice(GameFolderInfo folder, int gameCount) => new()
    {
        Title = Localizer.Get("GameFolder.Notice.BindingSucceeded"),
        Message = Localizer.Get("GameFolder.Notice.BoundDirectory", GetDisplayName(folder)) + "\n" +
                  Localizer.Get("GameFolder.Notice.DetectedGames", gameCount),
        NoticeType = NoticeType.Success
    };

    internal static async Task<List<VersionConfig>?> ScanAsync(GameFolderInfo folder)
    {
        try
        {
            return await GameInfoHelper.GetVersionConfigsAsync(folder.GameFolderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                      or NotSupportedException)
        {
            Console.WriteLine(ex);
            return null;
        }
    }

    private static void ShowNotice(string key, NoticeType type, params object[] arguments)
    {
        var i18n = I18nManager.Instance;
        GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
        {
            Title = i18n["Setting.Game.Folders.Title"],
            Message = string.Format(i18n[key], arguments),
            NoticeType = type
        });
    }
}
