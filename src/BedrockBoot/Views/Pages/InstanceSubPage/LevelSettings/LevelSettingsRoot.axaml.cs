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
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Models.Pack.Game.Archive;
using BedrockBoot.Standard.Entity.Game.Pack.Archive;
using BedrockBoot.Standard.Interface;

namespace BedrockBoot.Views.Pages.InstanceSubPage.LevelSettings;

public partial class LevelSettingsRoot : ISetting
{
    public LevelSettingsRoot()
    {
        InitializeComponent();
    }

    public LevelSettingsRoot(ArchiveInfo info, bool openBackup = false) : this()
    {
        ArchiveCheck.EnsureLevelData(info);
        LevelNameLabel.Text = info.LevelWorldData.LevelName;

        // 两个入口和手动切换使用同一条导航路径，避免加载时默认选中项覆盖入口选择。
        NavBar.SelectionChanged += (_, _) => NavigateToSelectedTab(info);
        NavBar.SelectedItem = openBackup ? BackupTab : WorldSettingsTab;
    }

    public Action? BackAction { get; set; }

    private void BackBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        BackAction?.Invoke();
    }

    private void NavigateToSelectedTab(ArchiveInfo info)
    {
        if (NavBar.SelectedItem is not ListBoxItem item) return;

        UserControl? page = item.Tag switch
        {
            "Backup" => new LevelSettingsBackup(info),
            "Setting" => new LevelSettingsEditor(info),
            "Controls" => new LevelSettingsControls(info),
            "Addon" => new LevelSettingsPack(info),
            "Structure" => new LevelSettingsStructure(info),
            _ => null
        };

        if (page != null) NavigationFrame.NavigateTo(page);
    }
}
