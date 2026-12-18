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

using Avalonia.Controls;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Views.Pages.InstanceSubPage.DrawContent.ContentView;
using BedrockBoot.Views.Pages.InstanceSubPage.LevelSettings;

namespace BedrockBoot.Views.Pages.InstanceSubPage.DrawContent;

public partial class InstanceSave : UserControl
{
    public InstanceSave()
    {
        IsEdit = false;
        InitializeComponent();
    }



    public InstanceSave(VersionConfig versionInfo) : this()
    {
        VersionInfo = versionInfo;
        UpdateUI();
    }

    public VersionConfig VersionInfo { get; set; }
    public bool IsEdit { get; set; }

    private void UpdateUI()
    {
        OnNavigatedTo(true);
    }

    public void OnNavigatedTo(bool isSavesView, object page = null)
    {
        void OpenWorld(BedrockBoot.Standard.Entity.Game.Pack.Archive.ArchiveInfo info, bool backups) =>
            OnNavigatedTo(false, new LevelSettingsRoot(info, backups) { BackAction = () => OnNavigatedTo(true) });
        if (isSavesView)
            NavigationFrame.NavigateTo(new SavesView(VersionInfo)
            {
                EditAction = info => OpenWorld(info, false),
                BackupAction = info => OpenWorld(info, true)
            });
        else
            NavigationFrame.NavigateTo((UserControl)page);
    }
}