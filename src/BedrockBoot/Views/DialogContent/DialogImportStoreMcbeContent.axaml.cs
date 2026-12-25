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
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogImportStoreMcbeContent : UserControl
{
    private readonly List<(string Xuid, CheckBox Box)> _userCheckBoxes = new();
    private readonly List<StoreMcbeUserInfo> _targetUsers = new();

    public DialogImportStoreMcbeContent()
    {
        InitializeComponent();
    }

    public DialogImportStoreMcbeContent(StoreMcbeSourceInfo source, List<StoreMcbeUserInfo>? targetUsers = null) : this()
    {
        var i18n = I18nManager.Instance;
        SourceSummaryText.Text = string.Format(
            i18n["Dialog.ImportStore.Summary.Format"],
            source.SourcePath,
            source.WorldCount);

        IncludeUsersCheckBox.IsEnabled = source.UserFolderCount > 0;
        IncludeUsersCheckBox.IsChecked = source.UserFolderCount > 0;

        foreach (var user in source.Users)
        {
            var box = new CheckBox
            {
                Content = string.Format(i18n["Dialog.ImportStore.UserItem.Format"], user.Xuid, user.WorldCount),
                IsChecked = true,
                FontSize = 12
            };
            box.IsCheckedChanged += OnSelectionChanged;
            _userCheckBoxes.Add((user.Xuid, box));
            SourceUsersList.Children.Add(box);
        }

        if (targetUsers is { Count: > 0 })
        {
            _targetUsers.AddRange(targetUsers);
            TargetXuidComboBox.Items.Add(new ComboBoxItem
            {
                Content = i18n["Dialog.ImportStore.TargetXuid.KeepOriginal"],
                Tag = null
            });
            foreach (var targetUser in _targetUsers)
            {
                TargetXuidComboBox.Items.Add(new ComboBoxItem
                {
                    Content = string.Format(i18n["Dialog.ImportStore.TargetXuid.ItemFormat"], targetUser.Xuid, targetUser.WorldCount),
                    Tag = targetUser.Xuid
                });
            }
            TargetXuidComboBox.SelectedIndex = 0;
        }

        IncludeSharedCheckBox.IsEnabled = source.HasSharedPacks;
        IncludeSharedCheckBox.IsChecked = source.HasSharedPacks;

        IncludePremiumCacheCheckBox.IsEnabled = source.HasPremiumCache;
        IncludePremiumCacheCheckBox.IsChecked = source.HasPremiumCache;

        UpdateUserSelectionVisibility();
    }

    private void OnSelectionChanged(object? sender, RoutedEventArgs e)
        => UpdateUserSelectionVisibility();

    private void UpdateUserSelectionVisibility()
    {
        var includeUsers = IncludeUsersCheckBox.IsChecked == true;
        SourceUsersPanel.IsVisible = includeUsers && _userCheckBoxes.Count > 0;

        var selectedCount = _userCheckBoxes.Count(x => x.Box.IsChecked == true);
        TargetXuidPanel.IsVisible = includeUsers && selectedCount == 1 && _targetUsers.Count > 0;
    }

    private List<string> GetSelectedXuids()
        => _userCheckBoxes.Where(x => x.Box.IsChecked == true).Select(x => x.Xuid).ToList();

    public bool HasAnySelected
    {
        get
        {
            var usersSelected = IncludeUsersCheckBox.IsChecked == true &&
                                (_userCheckBoxes.Count == 0 || _userCheckBoxes.Any(x => x.Box.IsChecked == true));
            return usersSelected ||
                   IncludeSharedCheckBox.IsChecked == true ||
                   IncludePremiumCacheCheckBox.IsChecked == true;
        }
    }

    public StoreMcbeMigrationConfig BuildConfig(string sourcePath, VersionConfig target)
    {
        var selectedXuids = GetSelectedXuids();
        var targetXuid = TargetXuidPanel.IsVisible && TargetXuidComboBox.SelectedItem is ComboBoxItem item
            ? item.Tag as string
            : null;

        return new StoreMcbeMigrationConfig
        {
            SourcePath = sourcePath,
            TargetVersionConfig = target,
            IncludeUsersData = IncludeUsersCheckBox.IsChecked == true,
            IncludeSharedPacks = IncludeSharedCheckBox.IsChecked == true,
            IncludePremiumCache = IncludePremiumCacheCheckBox.IsChecked == true,
            SelectedUserXuids = IncludeUsersCheckBox.IsChecked == true ? selectedXuids : null,
            TargetUserXuid = targetXuid
        };
    }
}
