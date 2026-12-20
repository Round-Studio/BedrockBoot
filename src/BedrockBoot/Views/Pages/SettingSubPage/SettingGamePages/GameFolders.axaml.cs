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
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using BedrockBoot.Core.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingGamePages;

public partial class GameFolders : ISettingPage
{
    public bool IsEdit;

    public GameFolders()
    {
        InitializeComponent();
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "Setting.Game.Breadcrumb.Root",
                ItemClickAction = s => MainSettingPage.NavigateTo(new SettingGame())
            },
            new()
            {
                ItemName = "Setting.Game.Folders.Title"
            }
        };

        UpdateUI();
        IsEdit = true;
    }

    private void AddFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogAddGameFolderContent();

        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Setting.Game.Folders.Dialog.Add.Title"],
            Content = dialog,
            CloseButtonText = I18nManager.Instance["Setting.Game.Folders.Dialog.Add.Action"],
            SecondaryButtonText = I18nManager.Instance["MainWindow.Common.Cancel"],
            PrimaryButtonText = I18nManager.Instance["Setting.Game.Folders.Dialog.Add.ImportOther"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = async () =>
            {
                var folder = dialog.GetNewFolder();
                if (folder == null || !GameFolderHelper.TryRegister(folder)) return;

                await GameFolderHelper.ShowBoundAsync(folder);
                UpdateUI();
            },
            PrimaryAction = () =>
            {
                Models.Global.GlobalModel.MainWindow.OpenDraw(new DrawImportOtherLauncherContent(),
                    I18nManager.Instance["Setting.Game.Folders.Draw.Import.Title"]);
            }
        });
    }

    private void UpdateUI()
    {
        IsEdit = false;
        ListBox.Children.Clear();
        DataFolder.Items.Clear();

        DataFolder.Items.Add("独立于实例");
        DataFolder.Items.Add("进程根目录");
        DataFolder.Items.Add("游戏根目录");
        DataFolder.Items.Add("全局游戏目录");
        DataFolder.Items.Add("官方游戏目录");

        GlobalModel.Config.Data.GameFolders.ForEach(folder =>
        {
            ListBox.Children.Add(new GameFolderSettingItem(folder, UpdateUI));
        });
        GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder.ForEach(folder =>
        {
            DataFolder.Items.Add(folder);
        });
        
        DeleteFolderBtn.IsEnabled = false;
        if ((int)GlobalModel.Config.Data.PublicGameConfig.PublicDataFolderType >= 5)
        {
            DataFolder.SelectedIndex =
                GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder.FindIndex(x =>
                    x == GlobalModel.Config.Data.PublicGameConfig.PublicSelectFolder) + 5;
            DeleteFolderBtn.IsEnabled = true;
        }
        else
        {
            DataFolder.SelectedIndex = (int)GlobalModel.Config.Data.PublicGameConfig.PublicDataFolderType;
        }
        
        IsEdit = true;
    }

    private async void AddDataFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        var folders = await TopLevel.GetTopLevel(this).StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = I18nManager.Instance["Dialog.AddFolder.Picker.Title"],
                AllowMultiple = false
            });

        if (folders.Count <= 0)
            return;
        
        var folder = folders[0];
        var path = folder.Path.LocalPath;

        if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Path is null");
        GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder.Add(path);
        GlobalModel.Config.Save();
        
        UpdateUI();
    }

    private void DataFolder_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            DeleteFolderBtn.IsEnabled = false;
            if (DataFolder.SelectedIndex >= 5)
            {
                GlobalModel.Config.Data.PublicGameConfig.PublicDataFolderType = GamePublicDataFolderType.Custom;
                GlobalModel.Config.Data.PublicGameConfig.PublicSelectFolder =
                    GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder[DataFolder.SelectedIndex - 5];
                DeleteFolderBtn.IsEnabled = true;
            }
            else
            {
                GlobalModel.Config.Data.PublicGameConfig.PublicDataFolderType = (GamePublicDataFolderType)DataFolder.SelectedIndex;
            }
            
            GlobalModel.Config.Save();
        }
    }

    private void DeleteFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        GlobalModel.Config.Data.PublicGameConfig.PublicDataFolderType = GamePublicDataFolderType.Instance;
        GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder.RemoveAt(DataFolder.SelectedIndex - 5);
        GlobalModel.Config.Save();
        UpdateUI();
    }
}