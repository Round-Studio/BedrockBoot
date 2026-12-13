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
