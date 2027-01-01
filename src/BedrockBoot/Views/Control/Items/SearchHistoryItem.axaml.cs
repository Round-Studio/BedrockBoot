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
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Enum.Search;

namespace BedrockBoot.Views.Control.Items;

public partial class SearchHistoryItem : UserControl
{
    private readonly SearchInfo _info;

    public SearchHistoryItem()
    {
        InitializeComponent();
    }

    public SearchHistoryItem(SearchInfo info) : this()
    {
        _info = info;
        SearchType.Text = info.Type switch
        {
            SearchResourceType.Minecraft => "Minecraft",
            SearchResourceType.ResourcePack => I18nManager.Instance["Instance.Packs.Tab.Resource"],
            SearchResourceType.Mcpedl => I18nManager.Instance["Download.Mcpedl.Source"],
            SearchResourceType.PluginPack => I18nManager.Instance["Draw.Instance.Tab.Plugins"],
            SearchResourceType.LeviLaminaMods => I18nManager.Instance["UI.Item.SearchType.LeviLaminaMod"],
            SearchResourceType.DllMods => "DllMods",
            _ => I18nManager.Instance["CrashReport.Unknown"]
        };
        SearchKey.Text = info.Key;
    }

    public Action<SearchInfo>? SearchAction { get; set; }

    private void Button_OnClick(object? sender, RoutedEventArgs e)
    {
        SearchAction?.Invoke(_info);
    }
}