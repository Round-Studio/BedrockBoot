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
using BedrockBoot.Models.Pack.Game.ShareData;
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
        Card.Description = GameFolderInfo.GameFolderPath;

        ShareDataFolderLabel.Text = GameFolderInfo.Config.Data.IsEnableShareData ? "已启用" : "已禁用";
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

    private void ShareDataBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (GameFolderInfo.Config.Data.IsEnableShareData)
        {
            DialogHost.Show(new()
            {
                Title = "关闭资源共享",
                Content = "您确定要关闭该目录的资源共享吗？\n" +
                          "关闭后将自动恢复先前构建索引时移除的资源文件。",
                CloseButtonText = "我要关闭",
                PrimaryButtonText = "取消",
                AccountButton = DialogButtons.CloseButton,
                CloseAction = () => RunShareData(false)
            });
        }
        else
        {
            DialogHost.Show(new()
            {
                Title = "开启资源共享",
                Content = "您确定要打开该目录的资源共享吗？\n" +
                          "打开后将对您的目录进行引索的构建。",
                CloseButtonText = "我要开启",
                PrimaryButtonText = "取消",
                AccountButton = DialogButtons.CloseButton,
                CloseAction = () => RunShareData(true)
            });
        }
    }

    /// <summary>
    ///     弹出不可取消的进度对话框，遍历目录下所有实例构建引索（isEnable）或还原资源文件
    /// </summary>
    private void RunShareData(bool isEnable)
    {
        // 不配置任何按钮，对话框没有关闭入口，只能由启动器处理完后关闭
        DialogHost.Show(new DialogInfo
        {
            Title = isEnable ? "开启资源共享" : "关闭资源共享",
            Content = new DialogShareDataProgressContent(new ShareCore(GameFolderInfo.GameFolderPath), isEnable,
                failed =>
                {
                    UpdateUI();
                    CallBack?.Invoke();

                    if (failed.Count > 0)
                    {
                        DialogHost.Show(new DialogInfo
                        {
                            Title = "部分实例处理失败",
                            Content = "以下实例处理失败，资源文件可能不完整：\n" + string.Join("\n", failed),
                            CloseButtonText = "确定",
                            AccountButton = DialogButtons.CloseButton
                        });
                    }

                    DialogHost.Close();
                })
        });
    }
}