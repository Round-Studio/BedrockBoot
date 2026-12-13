using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Styling;
using BedrockBoot.Models.Style;

namespace BedrockBoot.Converters;

public sealed class LabelBoxBackgroundConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var background = values[0] as IBrush;
        if (background is not ISolidColorBrush solid || values[1] is not ThemeVariant variant)
            return background;

        var dark = variant == ThemeVariant.Dark;
        var foreground = dark ? Colors.Black : Colors.White;
        var color = solid.Color;
        if (solid.Opacity == 1 && color.A == 255 && AccentPalette.Contrast(color, foreground) >= 4.5)
            return background;

        // Keep the status hue and adapt the fill when the inherited text color needs more contrast.
        return new SolidColorBrush(AccentPalette.Create(color).Map(dark).Fill);
    }
}
