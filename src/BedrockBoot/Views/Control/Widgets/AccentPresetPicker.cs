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
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using BedrockBoot.Models.Style;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.View;

namespace BedrockBoot.Views.Control.Widgets;

public sealed class AccentPresetPicker : ItemView
{
    protected override Type StyleKeyOverride => typeof(ItemView);

    private List<string> _colors = [];

    internal Color? SelectedColor => SelectedItem is ItemViewItem { Tag: string hex } ? Color.Parse(hex) : null;

    internal void SetColors(IReadOnlyList<string> colors)
    {
        if (_colors.SequenceEqual(colors))
            return;

        _colors = colors.ToList();
        ItemsSource = _colors.Select(CreateSwatch).ToArray();
    }

    internal void SelectColor(Color? color) =>
        SelectedIndex = color is { } value ? _colors.IndexOf(AccentThemeService.Hex(value)) : -1;

    private static ItemViewItem CreateSwatch(string hex)
    {
        var item = new ItemViewItem
        {
            Tag = hex,
            Content = new Border { Background = Brush.Parse(hex), CornerRadius = new CornerRadius(6) },
            Width = 48,
            Height = 48,
            ClipToBounds = true
        };
        AutomationProperties.SetName(item, hex);
        ToolTip.SetTip(item, hex);
        return item;
    }
}
