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
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Pack.Game.ShareData;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;
using OnePointUI.Avalonia.Base.Entry;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Models.Global;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogDeleteGameContent : UserControl
{
    public DialogDeleteGameContent()
    {
        InitializeComponent();
    }

    private readonly bool _closeDrawer = true;

    public DialogDeleteGameContent(VersionConfig versionInfo, bool closeDrawer = true) : this()
    {
        VersionInfo = versionInfo;
        _closeDrawer = closeDrawer;

        Delete();
    }

    public VersionConfig VersionInfo { get; set; }

    public void Delete()
    {
        var path = VersionInfo?.VersionPath;
        // 在启动后台删除前同步登记删除保护，防止抽屉定时器、FileSystemWatcher 或列表刷新在删除中途重建 config。
        var deletionScope = GameInfoHelper.BeginInstanceDeletion(path);

        Task.Run(() =>
        {
            using (deletionScope)
            {
                Exception? deleteError = null;
                string? sharedRoot = null;
                var deleted = false;

                try
                {
                    if (string.IsNullOrEmpty(path))
                    {
                        Console.WriteLine(@"删除实例失败：版本目录为空");
                        deleteError = new InvalidOperationException(Localizer.Get(DeleteKey + "Failed.Title"));
                        return;
                    }

                    if (!Path.Exists(path))
                    {
                        Console.WriteLine($@"版本目录已不存在，跳过删除：{path}");
                        deleted = true;
                        return;
                    }

                    Console.WriteLine($@"即将递归删除文件夹：{path}");
                    InstanceDirectoryCleaner.DeleteDirectory(path);
                    deleted = true;
                    try
                    {
                        if (VersionInfo?.Info?.BuildType == BedrockLauncher.Core.MinecraftBuildTypeVersion.GDK &&
                            Directory.GetParent(Path.TrimEndingDirectorySeparator(path))?.Parent?.FullName is { } root &&
                            ShareCore.IsEnableShareData(root)) sharedRoot = root;
                    }
                    catch (Exception ex) { Console.WriteLine(ex); }
                    Console.WriteLine(@"删除完成");
                }
                catch (Exception e)
                {
                    deleteError = e;
                    Console.WriteLine($@"删除实例失败：{e.Message}");
                }
                finally
                {
                    Dispatcher.UIThread.Post(async () =>
                    {
                        await DialogHost.Close();
                        MainManager.RefreshVersionLists();
                        var exists = path != null && Path.Exists(path);
                        if (path != null)
                        {
                            if (!exists)
                                CacheSettings.InstanceDeleted(path);
                            else
                                _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(path);
                        }

                        if (deleteError != null && exists)
                        {
                            if (_closeDrawer) GlobalModel.MainWindow?.CloseDraw();
                            DialogHost.Show(new DialogInfo
                            {
                                Title = Localizer.Get(DeleteKey + "Failed.Title"),
                                Content = string.Format(Localizer.Get(DeleteKey + "Failed.Content"), deleteError.Message),
                                CloseButtonText = Localizer.Get("Shared.Action.Confirm")
                            });
                            return;
                        }

                        if (_closeDrawer) GlobalModel.MainWindow?.CloseDraw();
                        if (deleted && !exists && sharedRoot != null) AskToScan(path!, sharedRoot);
                    });
                }
            }
        });
    }

    private const string CacheKey = "Settings.Universal.Cache.";
    private const string DeleteKey = "Instance.Control.Delete.";

    private static void AskToScan(string path, string root)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = Localizer.Get(CacheKey + "ScanUnused"),
            Content = Localizer.Get(CacheKey + "ScanUnusedPrompt", root),
            CloseButtonText = Localizer.Get("MainWindow.Common.Cancel"),
            PrimaryButtonText = Localizer.Get(CacheKey + "StartScan"),
            PrimaryAction = () => _ = ScanUnusedAsync(path, root)
        });
    }

    private static async Task ScanUnusedAsync(string path, string root)
    {
        string message;
        try
        {
            var assets = await Task.Run(() => SharedAssetStorage.Scan(root));
            CacheSettings.InstanceDeleted(path, assets);
            message = GameDirectoryStorageCard.AssetWarning(assets);
            if (message.Length == 0 && assets.Unused.Count > 0)
            {
                DirectoryStorageSettings.ConfirmCleanup(assets);
                return;
            }
            if (message.Length == 0) message = Localizer.Get(CacheKey + "NoUnusedAssets");
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            message = Localizer.Get(CacheKey + "InstalledFailed");
        }
        DialogHost.Show(new DialogInfo
        {
            Title = Localizer.Get(CacheKey + "ScanUnused"),
            Content = message,
            CloseButtonText = Localizer.Get("Shared.Action.Confirm")
        });
    }
}
