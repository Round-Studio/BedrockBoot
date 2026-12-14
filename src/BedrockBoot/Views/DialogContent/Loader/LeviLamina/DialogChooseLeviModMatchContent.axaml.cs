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
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Views.Control.Items.Instance.Mods;

namespace BedrockBoot.Views.DialogContent.Loader.LeviLamina;

/// <summary>
///     多匹配来源选择框：每个未定模组一条 LeviModMatchItem，右侧 ComboBox 选来源，默认第一项。
///     滚动由 DialogHost 的 ScrollViewer 承担，这里不套。
/// </summary>
public partial class DialogChooseLeviModMatchContent : UserControl
{
    private readonly List<ModUpdateInfo> _items;
    private readonly List<LeviModMatchItem> _itemControls = new();

    public DialogChooseLeviModMatchContent()
    {
        InitializeComponent();
    }

    public DialogChooseLeviModMatchContent(List<ModUpdateInfo> items) : this()
    {
        _items = items;
        BuildList();
    }

    private void BuildList()
    {
        if (_items == null) return;

        MatchList.Children.Clear();
        _itemControls.Clear();

        foreach (var info in _items)
        {
            var item = new LeviModMatchItem(info);
            _itemControls.Add(item);
            MatchList.Children.Add(item);
        }
    }

    /// <summary>对话框关闭后取回用户的选择：每个模组与其选中的候选来源（未选的跳过）。</summary>
    public List<(ModUpdateInfo Info, LeviModEntry Entry)> GetSelections()
    {
        var selections = new List<(ModUpdateInfo, LeviModEntry)>();

        foreach (var pair in _itemControls.Zip(_items))
        {
            var entry = pair.First.Selected;
            if (entry != null) selections.Add((pair.Second, entry));
        }

        return selections;
    }
}
