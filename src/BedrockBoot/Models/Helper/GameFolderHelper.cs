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
        ShowBound(folder, await ScanAsync(folder));
    }

    internal static void ShowBound(GameFolderInfo folder, ScanResult scan)
    {
        if (!CoreGlobalModel.Config.Data.GameFolders.Contains(folder)) return;

        if (scan.Games is { } games)
            GlobalModel.MainWindow?.Notice.AddNotice(CreateBoundNotice(folder, games.Count));
        else if (scan.ErrorKey != null)
            GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
            {
                Title = Localizer.Get("GameFolder.Notice.BoundDirectory", GetDisplayName(folder)),
                Message = Localizer.Get(scan.ErrorKey),
                NoticeType = NoticeType.Warning
            });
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

    // 只有扫描成功且 Games 为空列表时，才允许快速安装。扫描本身不弹通知。
    internal readonly record struct ScanResult(List<VersionConfig>? Games, string? ErrorKey = null);

    internal static Task<ScanResult> ScanAsync(GameFolderInfo folder) => ScanAsync(folder, OperatingSystem.IsMacOS());

    internal static async Task<ScanResult> ScanAsync(GameFolderInfo folder, bool verifyEmpty)
    {
        try
        {
            var path = folder.GameFolderPath;
            var games = await Task.Run(() => GameInfoHelper.GetVersionConfigs(path, verifyEmpty));
            return new ScanResult(games);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                      or NotSupportedException)
        {
            Console.WriteLine(ex);
            return ScanFailure(ex);
        }
    }

    internal static ScanResult ScanFailure(Exception error) => new(null, error switch
    {
        UnauthorizedAccessException when OperatingSystem.IsMacOS() => "GameFolder.Scan.MacAccessDenied",
        DirectoryNotFoundException or FileNotFoundException => "GameFolder.Scan.Missing",
        _ => null
    });

    internal static void ShowScanFailure(string key) =>
        ShowNotice(key, NoticeType.Warning);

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
