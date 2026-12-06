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
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Config;
using BedrockBoot.Standard.Entity.Info.Xbox;
using BedrockBoot.Standard.Entity.Manifest;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.GravityCone;
using BedrockBoot.GravityCone.Entry;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Archive;
using BedrockBoot.Views.Windows;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;

namespace BedrockBoot.Models.Global;

public class GlobalModel
{
    public static GravityConeClient? GravityConeClient { get; set; } = null;
    public static RoomState? CurrentRoomState { get; set; } = null;
    public static MainWindow MainWindow;
    public static TaskManager TaskManager { get; set; } = new();
    public static bool IsAbleToLaunchGame { get; set; } = false;
    public static bool IsProgressRunning { get; set; } = false;
    public static FunctionOptionEntry FunctionOption { get; set; }
    public static CustomManifest CustomManifest { get; set; } = new();

#if RELEASE
    public static string BodyVersion =>
        $"{Assembly.GetExecutingAssembly().GetName().Version!.ToString()}-{CheckUpdate.GetBodyUpdateType()}";
#else
    public static string BodyVersion => "LocalBuild-Debug";
#endif

    public static Action? MainPageUpdateInstance { get; set; }

    public static PaperConnectCore PaperConnectCore { get; set; }
    public static List<string> ETPublicServer { get; set; }
    public static XboxUserInfo XboxUserInfo { get; set; }
    public static AppRunType AppRunType { get; set; } = AppRunType.Default;
    public static bool IsNetworkAvailable { get; set; }
    public static ArchiveBackup ArchiveBackup { get; } = new();

    public static List<OtherLauncherInfo> OtherLauncher = new()
    {
        new OtherLauncherInfo() // BMCBL
        {
            Name = "BMCBL",
            IconUrl = "avares://BedrockBoot/Assets/Icon/Other/BMCBL.png",
            IsExists = false,
            OnImport = async _ =>
            {
                var storageProvider = TopLevel.GetTopLevel(GlobalModel.MainWindow);
                if (storageProvider == null)
                {
                    Console.WriteLine(@"无法获取主窗口的顶层存储提供程序");
                    return;
                }

                var options = new FilePickerOpenOptions
                {
                    Title = I18nManager.Instance["Global.ChooseBmcbl"],
                    AllowMultiple = false,
                    FileTypeFilter = new[]
                    {
                        new FilePickerFileType(I18nManager.Instance["FileType.Exe"])
                        {
                            Patterns = new[] { "*.exe" }
                        }
                    }
                };

                var files = await storageProvider.StorageProvider.OpenFilePickerAsync(options);
                if (files != null && files.Count > 0)
                {
                    var selectedFile = files[0];

                    var filePath = selectedFile.Path.LocalPath;
                    var folder = Path.Combine(Path.GetDirectoryName(filePath), "BMCBL");
                    var realPath = Path.Combine(folder, "versions");
                    if (Directory.Exists(folder))
                    {
                        /*var inPath = Path.Combine(folder, GameInfoHelper.GetGameFolderRootName(currentFolder.GameFolderPath));
                        if (Directory.Exists(realPath) &&
                            !Directory.Exists(inPath))
                        {
                            Directory.CreateSymbolicLink(inPath, realPath);
                        }*/

                        BedrockBoot.Core.Global.GlobalModel.Config.Data.GameFolders.Add(new GameFolderInfo
                        {
                            GameFolderName = "BMCBL",
                            GameFolderPath = folder,
                            GameFolderType = GameFolderType.BMCBL
                        });
                        BedrockBoot.Core.Global.GlobalModel.Config.Save();

                        MainWindow?.CloseDraw();
                        DialogHost.Show(new DialogInfo
                        {
                            Title = I18nManager.Instance["Global.Import.Success.Title"],
                            Content = I18nManager.Instance["Global.Import.Bmcbl.Success"],
                            CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
                        });
                    }
                }
            }
        },
        new OtherLauncherInfo() // LeviLauncher
        {
            Name = "LeviLauncher",
            IconUrl = "avares://BedrockBoot/Assets/Icon/Other/LeviLauncher.png",
            ConfigFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "levilauncher.exe",
                "config.json"
            ),
            OnImport = s =>
            {
                var conf = new ConfigEntity<ConfigLeviLauncher>(s, false);
                /*var realPath = Path.Combine(conf.Data.BaseRoot, "versions");
                var inPath = Path.Combine(conf.Data.BaseRoot, GameInfoHelper.GetGameFolderRootName(currentFolder.GameFolderPath));
                if (!Directory.Exists(realPath)) Directory.CreateDirectory(realPath);

                if (!Directory.Exists(inPath)) Directory.CreateSymbolicLink(inPath, realPath);*/
                BedrockBoot.Core.Global.GlobalModel.Config.Data.GameFolders.Add(new GameFolderInfo
                {
                    GameFolderName = "LeviLauncher",
                    GameFolderPath = conf.Data.BaseRoot,
                    GameFolderType = GameFolderType.LeviLauncher
                });
                BedrockBoot.Core.Global.GlobalModel.Config.Save();

                GlobalModel.MainWindow.CloseDraw();
                DialogHost.Show(new DialogInfo
                {
                    Title = I18nManager.Instance["Global.Import.Success.Title"],
                    Content = I18nManager.Instance["Global.Import.Levi.Success"],
                    CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
                });
            }
        },
        new OtherLauncherInfo() // Portal
        {
        }
    };
}