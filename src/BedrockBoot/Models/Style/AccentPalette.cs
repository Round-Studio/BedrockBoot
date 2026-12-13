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
using Avalonia.Media;

namespace BedrockBoot.Models.Style;

internal sealed record AccentPalette(
    Color AccentLight3, Color AccentLight2, Color AccentLight1, Color Accent,
    Color AccentDark1, Color AccentDark2, Color AccentDark3)
{
    public static AccentPalette Create(Color color)
    {
        var tone = Oklch.FromColor(color);
        Color Light(double fraction) => tone.At(tone.L + (1 - tone.L) * fraction);
        Color Dark(double fraction) => tone.At(tone.L * fraction);
        return new(Light(0.66), Light(0.44), Light(0.23), Color.FromRgb(color.R, color.G, color.B),
            Dark(0.81), Dark(0.62), Dark(0.42));
    }

    public AccentRoles Map(bool dark)
    {
        var surface = Color.Parse(dark ? "#2D2D2D" : "#E8E8E7");
        var foreground = dark ? Colors.Black : Colors.White;
        var preferredFill = dark ? AccentLight2 : AccentDark1;
        var fillLightness = Math.Clamp(Oklch.FromColor(preferredFill).L,
            dark ? 0.73 : 0.40, dark ? 0.90 : 0.49);
        var tone = Oklch.FromColor(Accent);
        var direction = dark ? -1 : 1;

        Color Fill(double lightness) => Accessible(tone, lightness, color =>
            Contrast(color, foreground) >= 4.5 && Contrast(color, surface) >= 3);

        Color Accessible(Oklch targetTone, double lightness, Func<Color, bool> hasContrast)
        {
            var color = targetTone.At(lightness);
            while (!hasContrast(color))
            {
                lightness -= direction * 0.01;
                if (lightness is <= 0 or >= 1)
                    return dark ? Colors.White : Colors.Black;

                color = targetTone.At(lightness);
            }

            return color;
        }

        var textLightness = Oklch.FromColor(dark ? AccentLight3 : AccentDark2).L;
        // Metadata labels use less chroma and lower contrast against the page than action fills.
        var labelTone = tone with { C = tone.C * 0.45 };
        var labelFill = Accessible(labelTone, dark ? 0.63 : 0.54,
            color => Contrast(color, foreground) >= 4.5);
        // WinUI uses neutral disabled fills to remove emphasis.
        return new(Fill(fillLightness), Fill(fillLightness + direction * 0.036),
            Fill(fillLightness + direction * 0.072),
            Accessible(tone, textLightness, color => Contrast(color, surface) >= 4.5),
            foreground, Color.Parse(dark ? "#484848" : "#D0D0D0"),
            Color.Parse(dark ? "#C7C7C7" : "#535353"), Fill(fillLightness - 0.045), labelFill);
    }

    private static double Luminance(Color color) =>
        0.2126 * Oklch.Linear(color.R) + 0.7152 * Oklch.Linear(color.G) + 0.0722 * Oklch.Linear(color.B);

    internal static double Contrast(Color first, Color second)
    {
        var firstLuminance = Luminance(first);
        var secondLuminance = Luminance(second);
        return (Math.Max(firstLuminance, secondLuminance) + 0.05) /
               (Math.Min(firstLuminance, secondLuminance) + 0.05);
    }
}

internal sealed record AccentRoles(Color Fill, Color Hover, Color Pressed, Color Text, Color Foreground,
    Color Disabled, Color DisabledForeground, Color Border, Color LabelFill);

internal readonly record struct Oklch(double L, double C, double Hue)
{
    // OKLab matrices by Björn Ottosson. Chroma reduction maps to sRGB at a constant hue.
    public static Oklch FromColor(Color color)
    {
        var r = Linear(color.R);
        var g = Linear(color.G);
        var b = Linear(color.B);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var lightness = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        var a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var z = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        var chroma = Math.Sqrt(a * a + z * z);
        return new(lightness, chroma < 1e-7 ? 0 : chroma, Math.Atan2(z, a));
    }

    public Color At(double lightness)
    {
        lightness = Math.Clamp(lightness, 0, 1);
        var rgb = ToLinearRgb(lightness, C);
        if (!rgb.InGamut)
        {
            var lower = 0d;
            var upper = C;
            for (var step = 0; step < 20; step++)
            {
                var chroma = (lower + upper) / 2;
                if (ToLinearRgb(lightness, chroma).InGamut)
                    lower = chroma;
                else
                    upper = chroma;
            }

            rgb = ToLinearRgb(lightness, lower);
        }

        return Color.FromRgb(Encode(rgb.R), Encode(rgb.G), Encode(rgb.B));
    }

    private LinearRgb ToLinearRgb(double lightness, double chroma)
    {
        var a = chroma * Math.Cos(Hue);
        var b = chroma * Math.Sin(Hue);
        static double Cube(double value) => value * value * value;
        var l = Cube(lightness + 0.3963377774 * a + 0.2158037573 * b);
        var m = Cube(lightness - 0.1055613458 * a - 0.0638541728 * b);
        var s = Cube(lightness - 0.0894841775 * a - 1.2914855480 * b);
        return new(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    internal static double Linear(byte channel)
    {
        var value = channel / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static byte Encode(double channel)
    {
        channel = Math.Clamp(channel, 0, 1);
        var value = channel <= 0.0031308 ? 12.92 * channel : 1.055 * Math.Pow(channel, 1 / 2.4) - 0.055;
        return (byte)Math.Round(value * 255);
    }

    private readonly record struct LinearRgb(double R, double G, double B)
    {
        public bool InGamut => R is >= -1e-7 and <= 1.0000001 &&
                               G is >= -1e-7 and <= 1.0000001 &&
                               B is >= -1e-7 and <= 1.0000001;
    }
}
