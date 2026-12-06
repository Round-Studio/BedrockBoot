using System;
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

    public AccentPresetPicker()
    {
        foreach (var hex in AccentColor.Colors)
        {
            var item = new ItemViewItem
            {
                Content = new Border { Background = Brush.Parse(hex), CornerRadius = new CornerRadius(6) },
                Width = 48,
                Height = 48,
                ClipToBounds = true
            };
            AutomationProperties.SetName(item, hex);
            ToolTip.SetTip(item, hex);
            Items.Add(item);
        }
    }

    internal Color? SelectedColor => SelectedIndex >= 0 ? Color.Parse(AccentColor.Colors[SelectedIndex]) : null;

    internal void SelectColor(Color? color) =>
        SelectedIndex = color is { } value ? AccentColor.Colors.IndexOf(AccentThemeService.Hex(value)) : -1;
}
