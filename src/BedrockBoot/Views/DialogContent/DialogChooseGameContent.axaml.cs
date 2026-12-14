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
using Avalonia.Controls;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Models.Helper;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogChooseGameContent : ISetting
{
    private List<VersionConfig>? Versions;
    private readonly int? _preferredFolderIndex;
    public string? SelectUser => (InstanceUsers.SelectedItem as UserFolderItem)?.Folder;

    public DialogChooseGameContent() : this(null)
    {
    }

    internal DialogChooseGameContent(int? preferredFolderIndex)
    {
        _preferredFolderIndex = preferredFolderIndex;
        InitializeComponent();
        Update();
    }

    public DialogChooseGameContent(bool isEnableChooseUser = false) : this()
    {
        UserBox.IsVisible = isEnableChooseUser;
        if (isEnableChooseUser) UpdateUsers();
    }

    public VersionConfig? VersionConfig
    {
        get
        {
            var index = GameInstance.SelectedIndex;
            if (Versions is null || index < 0 || index >= Versions.Count)
                return null;
            return Versions[index];
        }
    }

    public void Update()
    {
        IsEnabled = false;
        try
        {
            GameFolder.Items.Clear();
            GlobalModel.Config.Data.GameFolders.ForEach(f =>
            {
                GameFolder.Items.Add(new ComboBoxItem
                {
                    Content = GameFolderHelper.GetDisplayLabel(f)
                });
            });

            var folderIndex = _preferredFolderIndex ?? GlobalModel.Config.Data.GameFolderSelIndex;
            GameFolder.SelectedIndex = (folderIndex >= 0 && folderIndex < GameFolder.Items.Count)
                ? folderIndex
                : (GameFolder.Items.Count > 0 ? 0 : -1);

            UpdateList();
            UpdateUsers();
        }
        finally
        {
            IsEnabled = true;
        }
    }

    public void UpdateList()
    {
        GameInstance.Items.Clear();

        var folderIndex = GameFolder.SelectedIndex;
        if (folderIndex < 0 || folderIndex >= GlobalModel.Config.Data.GameFolders.Count)
        {
            Versions = new List<VersionConfig>();
            GameInstance.SelectedIndex = -1;
            return;
        }

        var path = GlobalModel.Config.Data.GameFolders[folderIndex].GameFolderPath;
        Versions = GameInfoHelper.GetVersionConfigs(path) ?? new List<VersionConfig>();

        foreach (var v in Versions)
        {
            GameInstance.Items.Add(new ComboBoxItem
            {
                Content = $"{v.Info.VersionName} - {v.Info.Version}",
                Tag = v
            });
        }

        var savedIndex = GlobalModel.Config.Data.GameFolders[folderIndex].GameSelIndex;
        GameInstance.SelectedIndex = (savedIndex >= 0 && savedIndex < Versions.Count)
            ? savedIndex
            : (Versions.Count > 0 ? 0 : -1);
    }

    private void GameFolder_OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateList();

    private void GameInstance_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEnabled) UpdateUsers();
    }

    private void UpdateUsers()
    {
        if (!UserBox.IsVisible) return;
        if (VersionConfig is not { } instance)
        {
            InstanceUsers.ItemsSource = null;
            return;
        }

        var users = IsolationCore.GetInstanceUsers(instance);
        InstanceUsers.ItemsSource = GdkUserFolderHelper.GetItems(instance, users);
        InstanceUsers.SelectedIndex = users.Count > 0 ? 0 : -1;
    }
}