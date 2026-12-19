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
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogImportStoreMcbeContent : UserControl
{
    public DialogImportStoreMcbeContent()
    {
        InitializeComponent();
    }

    public DialogImportStoreMcbeContent(StoreMcbeSourceInfo source) : this()
    {
        SourceSummaryText.Text = string.Format(
            I18nManager.Instance["Dialog.ImportStore.Summary.Format"],
            source.SourcePath,
            source.WorldCount);

        IncludeUsersCheckBox.IsEnabled = source.UserFolderCount > 0;
        IncludeUsersCheckBox.IsChecked = source.UserFolderCount > 0;

        IncludeSharedCheckBox.IsEnabled = source.HasSharedPacks;
        IncludeSharedCheckBox.IsChecked = source.HasSharedPacks;

        IncludePremiumCacheCheckBox.IsEnabled = source.HasPremiumCache;
        IncludePremiumCacheCheckBox.IsChecked = source.HasPremiumCache;
    }

    public bool HasAnySelected =>
        IncludeUsersCheckBox.IsChecked == true ||
        IncludeSharedCheckBox.IsChecked == true ||
        IncludePremiumCacheCheckBox.IsChecked == true;

    public StoreMcbeMigrationConfig BuildConfig(string sourcePath, VersionConfig target) => new()
    {
        SourcePath = sourcePath,
        TargetVersionConfig = target,
        IncludeUsersData = IncludeUsersCheckBox.IsChecked == true,
        IncludeSharedPacks = IncludeSharedCheckBox.IsChecked == true,
        IncludePremiumCache = IncludePremiumCacheCheckBox.IsChecked == true
    };
}
