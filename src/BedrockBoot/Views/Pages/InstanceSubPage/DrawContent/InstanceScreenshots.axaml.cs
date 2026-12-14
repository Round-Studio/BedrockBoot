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

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Screenshots;
using BedrockBoot.Standard.Entity.Game.Pack.Screenshots;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Control.Items;

namespace BedrockBoot.Views.Pages.InstanceSubPage.DrawContent;

public partial class InstanceScreenshots : ISetting
{
    public InstanceScreenshots()
    {
        InitializeComponent();
    }

    public InstanceScreenshots(VersionConfig versionInfo) : this()
    {
        VersionInfo = versionInfo;
        UpdateUI();
    }

    public VersionConfig VersionInfo { get; set; }

    public void UpdateUI()
    {
        IsEdit = false;
        var users = new ScreenshotsManager(VersionInfo).GetScreenshots();
        UserChooseBox.ItemsSource = GdkUserFolderHelper.GetItems(VersionInfo, users.Keys);
        UserChooseBox.SelectedIndex = users.Count > 0 ? 0 : -1;
        UpdateScreenshots(users);

        IsEdit = true;
    }

    public void UpdateScreenshots()
    {
        UpdateScreenshots(new ScreenshotsManager(VersionInfo).GetScreenshots());
    }

    private void UpdateScreenshots(Dictionary<string, List<ScreenshotsInfo>> users)
    {
        ScreenshotsBox.Children.Clear();
        NullBox.IsVisible = true;
        if (UserChooseBox.SelectedItem is not UserFolderItem user ||
            !users.TryGetValue(user.Folder, out var screenshots)) return;

        screenshots.ForEach(ph => ScreenshotsBox.Children.Add(new ScreenshotsItem(ph)));
        NullBox.IsVisible = screenshots.Count == 0;
    }

    private void UserChooseBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
            UpdateScreenshots();
    }

    private void OpenFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (UserChooseBox.SelectedItem is not UserFolderItem user) return;
        var paths = new ScreenshotsManager(VersionInfo).GetInstanceScreenshotsPath();
        if (paths.TryGetValue(user.Folder, out var path)) PlatformCore.OpenFolder!.Open(path);
    }
}