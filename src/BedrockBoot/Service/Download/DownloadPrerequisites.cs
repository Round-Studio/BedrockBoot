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
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Views.Pages;
using BedrockBoot.Views.Pages.DownloadPage;
using BedrockBoot.Views.Pages.SetupPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Config = BedrockBoot.Core.Global.GlobalModel;
using GlobalModel = BedrockBoot.Models.Global.GlobalModel;

namespace BedrockBoot.Service.Download;

internal static class DownloadPrerequisites
{
    internal static bool RequireGameDirectory()
    {
        if (SetupImport.HasGameFolders) return true;

        ShowPrompt("Download.Prerequisite.NoDirectory.Title", "Download.Prerequisite.NoDirectory.Message",
            OpenDirectorySetup);
        return false;
    }

    internal static async Task<int?> RequireInstalledGameAsync()
    {
        if (!RequireGameDirectory()) return null;

        var config = Config.Config.Data;
        var folders = config.GameFolders.ToArray();
        var selectedIndex = config.GameFolderSelIndex;
        var indexes = Enumerable.Range(0, folders.Length).OrderByDescending(index => index == selectedIndex);
        string? scanError = null;
        foreach (var index in indexes)
        {
            var folder = folders[index];
            if (GameInfoHelper.GetExistingGameDirectory(folder.GameFolderPath) == null) continue;

            var scan = await GameFolderHelper.ScanAsync(folder);
            if (scan.Games == null) scanError ??= scan.ErrorKey ?? "Setup.Import.Preview.ScanFailed";
            if (scan.Games is { Count: > 0 })
            {
                var currentIndex = config.GameFolders.IndexOf(folder);
                if (currentIndex >= 0) return currentIndex;
            }
        }

        if (scanError != null)
            GameFolderHelper.ShowScanFailure(scanError);
        else if (RequireGameDirectory())
            ShowPrompt("Download.Prerequisite.NoGame.Title", "Download.Prerequisite.NoGame.Message",
                OpenMinecraftSearch);
        return null;
    }

    internal static async Task<IReadOnlyList<VersionConfig>> ScanInstalledGamesAsync()
    {
        var folders = Config.Config.Data.GameFolders.Where(folder =>
            GameInfoHelper.GetExistingGameDirectory(folder.GameFolderPath) != null).ToArray();
        var scans = await Task.WhenAll(folders.Select(GameFolderHelper.ScanAsync));
        return scans.SelectMany(scan => scan.Games ?? []).ToArray();
    }

    internal static void OpenMinecraftSearch()
    {
        var window = GlobalModel.MainWindow;
        if (window?.MainFrame.GetCurrentPage() is not MainPage main) return;

        window.CloseDraw();
        main.SelectTagPage("main:download");
        Dispatcher.UIThread.Post(() =>
        {
            if (main.MainFrame.GetCurrentPage() is DownloadRoot downloads)
                downloads.OpenMinecraftSearch();
        });
    }

    private static void OpenDirectorySetup()
    {
        var window = GlobalModel.MainWindow;
        if (window?.MainFrame.GetCurrentPage() is not MainPage) return;

        window.CloseDraw();
        window.MainFrame.NavigateTo(new SetupRoot(() => window.MainFrame.NavigateTo(new MainPage())));
    }

    private static void ShowPrompt(string title, string message, Action go)
    {
        var i18n = I18nManager.Instance;
        DialogHost.Show(new DialogInfo
        {
            Title = i18n[title],
            Content = i18n[message],
            PrimaryButtonText = i18n["Shared.Action.Cancel"],
            CloseButtonText = i18n["Download.Prerequisite.Go"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = go
        });
    }
}
