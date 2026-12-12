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
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Core;
using BedrockBoot.Views.DialogContent;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Control.Items;

public partial class GameFolderSettingItem : UserControl
{
    public GameFolderSettingItem()
    {
        InitializeComponent();
    }

    public GameFolderSettingItem(GameFolderInfo info, Action callBack) : this()
    {
        GameFolderInfo = info;
        CallBack = callBack;
        UpdateUI();
    }

    private static I18nManager i18n => I18nManager.Instance;

    public GameFolderInfo GameFolderInfo { get; set; } = null!;
    public Action? CallBack { get; set; }

    private void UpdateUI()
    {
        FolderNameBox.Text = GameFolderHelper.GetDisplayName(GameFolderInfo);
        SettingBtn.IsVisible = !GameInfoHelper.IsLauncherDirectoryEntry(GameFolderInfo.GameFolderPath);
        FolderType.Text = GameFolderInfo.GameFolderType.ToString();
        FolderType.IsVisible = GameFolderInfo.GameFolderType != GameFolderType.BedrockBoot;
        Card.Description = GameFolderHelper.GetDisplayPath(GameFolderInfo);
    }

    /// <summary>
    ///     使用系统文件管理器打开目录
    /// </summary>
    private void OpenFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(GameFolderInfo.GameFolderPath)) return;

        try
        {
            PlatformCore.OpenFolder!.Open(GameInfoHelper.ResolveGamePath(GameFolderInfo.GameFolderPath));
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"[Explorer] Failed to open folder: {ex.Message}");
        }
    }

    /// <summary>
    ///     删除该目录索引
    /// </summary>
    private void DeleteFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Setting.Folder.Delete.Title"],
            Content = i18n["Setting.Folder.Delete.Content"],
            PrimaryButtonText = i18n["MainWindow.Common.Delete"],
            CloseButtonText = i18n["MainWindow.Common.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            PrimaryAction = () =>
            {
                var folders = GlobalModel.Config.Data.GameFolders;
                var target = folders.Find(x =>
                    x.GameFolderPath == GameFolderInfo.GameFolderPath &&
                    x.GameFolderName == GameFolderInfo.GameFolderName);

                if (target != null)
                {
                    folders.Remove(target);
                    GlobalModel.Config.Save();
                    CallBack?.Invoke();
                }
            }
        });
    }

    /// <summary>
    ///     编辑现有目录配置
    /// </summary>
    private void SettingBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (GameInfoHelper.IsLauncherDirectoryEntry(GameFolderInfo.GameFolderPath)) return;

        var body = new DialogAddGameFolderContent
        {
            ShowLauncherDirectoryOption = false,
            FolderName = GameFolderInfo.GameFolderName,
            FolderPath = GameFolderInfo.GameFolderPath
        };

        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Setting.Folder.Edit.Title"],
            Content = body,
            SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
            CloseButtonText = i18n["MainWindow.Common.Save"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () =>
            {
                var folders = GlobalModel.Config.Data.GameFolders;
                // 查找原始对象进行修改
                var target = folders.Find(x =>
                    x.GameFolderPath == GameFolderInfo.GameFolderPath &&
                    x.GameFolderName == GameFolderInfo.GameFolderName);

                if (target != null)
                {
                    var isLauncherDirectory = GameInfoHelper.IsLauncherDirectoryEntry(body.FolderPath.Trim());
                    if (isLauncherDirectory && GameInfoHelper.IsGameFolderRegistered(GameInfoHelper.LauncherDirectoryEntry))
                    {
                        GameFolderHelper.ShowDuplicate();
                        return;
                    }

                    target.GameFolderName = isLauncherDirectory ? GameFolderHelper.LauncherDirectoryName : body.FolderName;
                    target.GameFolderPath = isLauncherDirectory ? GameInfoHelper.LauncherDirectoryEntry : body.FolderPath;

                    GlobalModel.Config.Save();

                    // 同步更新当前组件 UI
                    GameFolderInfo = target;
                    UpdateUI();

                    // 通知父级页面刷新列表
                    CallBack?.Invoke();
                }
            }
        });
    }
}