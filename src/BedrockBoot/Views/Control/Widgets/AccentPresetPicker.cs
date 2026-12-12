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
