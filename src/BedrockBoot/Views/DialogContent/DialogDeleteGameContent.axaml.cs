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

    public DialogDeleteGameContent(VersionConfig versionInfo) : this()
    {
        VersionInfo = versionInfo;

        Delete();
    }

    public VersionConfig VersionInfo { get; set; }

    public void Delete()
    {
        Task.Run(() =>
        {
            var path = VersionInfo?.VersionPath;

            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    Console.WriteLine(@"删除实例失败：版本目录为空");
                    return;
                }

                if (!Directory.Exists(path))
                {
                    Console.WriteLine($@"版本目录已不存在，跳过删除：{path}");
                    return;
                }

                Console.WriteLine($@"即将递归删除文件夹：{path}");
                Directory.Delete(path, true);
                Console.WriteLine(@"删除完成");
            }
            catch (Exception e)
            {
                Console.WriteLine($@"删除实例失败：{e.Message}");
            }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    DialogHost.Close();
                    GlobalModel.MainWindow?.CloseDraw();
                    MainManager.RefreshVersionLists();
                });
            }
        });
    }
}