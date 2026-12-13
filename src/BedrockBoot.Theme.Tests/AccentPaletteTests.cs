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

using Avalonia.Media;
using BedrockBoot.Models.Style;
using BedrockBoot.Standard.Entity;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class AccentPaletteTests
{
    public static TheoryData<string> ColorsToTest => new(
        AccentColor.Colors.Concat(["#000000", "#010101", "#FFFFFF", "#FEFEFE", "#0000FF", "#FF0000",
            "#00FF00", "#FF00FF", "#FFFF00", "#00FFFF", "#012007", "#FFFFFC"]));

    [Theory]
    [InlineData("#FF0000", 0.627955, 0.257683)]
    [InlineData("#00FF00", 0.866440, 0.294827)]
    [InlineData("#0000FF", 0.452014, 0.313214)]
    [InlineData("#808080", 0.599871, 0)]
    public void OklchMatchesReferenceAndRoundTrips(string hex, double lightness, double chroma)
    {
        var color = Color.Parse(hex);
        var tone = Oklch.FromColor(color);
        Assert.Equal(lightness, tone.L, 5);
        Assert.Equal(chroma, tone.C, 5);
        Assert.Equal(color, tone.At(tone.L));
    }

    [Theory]
    [MemberData(nameof(ColorsToTest))]
    public void ShadesPreserveBaseAndLightnessOrder(string hex)
    {
        var color = Color.Parse(hex);
        var palette = AccentPalette.Create(color);
        Assert.Equal(color, palette.Accent);
        var ascending = new[]
        {
            palette.AccentDark3, palette.AccentDark2, palette.AccentDark1, palette.Accent,
            palette.AccentLight1, palette.AccentLight2, palette.AccentLight3
        };
        var tones = ascending.Select(Oklch.FromColor).ToArray();
        var hue = tones[3].Hue;
        for (var index = 0; index < tones.Length; index++)
        {
            Assert.Equal(255, ascending[index].A);
            if (index > 0)
                Assert.True(tones[index - 1].L <= tones[index].L);
            // 8-bit quantization can move the hue by several degrees in dark shades.
            if (tones[index].C > 0.03)
                Assert.InRange(Math.Abs(Math.IEEERemainder(tones[index].Hue - hue, Math.Tau)), 0, 0.10);
        }
    }

    [Theory]
    [MemberData(nameof(ColorsToTest))]
    public void ThemeRolesKeepContrastAndDistinctInteractiveStates(string hex)
    {
        var palette = AccentPalette.Create(Color.Parse(hex));
        var light = palette.Map(false);
        var dark = palette.Map(true);
        Assert.True(AccentPalette.Contrast(light.Fill, Colors.Black) <
                    AccentPalette.Contrast(dark.Fill, Colors.Black));
        Check(light, "#E8E8E7", Colors.White);
        Check(dark, "#2D2D2D", Colors.Black);

        static void Check(AccentRoles roles, string background, Color foreground)
        {
            var surface = Color.Parse(background);
            Assert.Equal(foreground, roles.Foreground);
            Assert.Equal(3, new[] { roles.Fill, roles.Hover, roles.Pressed }.Distinct().Count());
            foreach (var fill in new[] { roles.Fill, roles.Hover, roles.Pressed })
            {
                Assert.True(AccentPalette.Contrast(fill, roles.Foreground) >= 4.5);
                Assert.True(AccentPalette.Contrast(fill, surface) >= 3);
            }
            Assert.True(AccentPalette.Contrast(roles.Text, surface) >= 4.5);
            Assert.True(AccentPalette.Contrast(roles.LabelFill, foreground) >= 4.5);
            Assert.True(AccentPalette.Contrast(roles.LabelFill, surface) < AccentPalette.Contrast(roles.Fill, surface));
            Assert.True(AccentPalette.Contrast(roles.Disabled, roles.DisabledForeground) >= 4.5);
        }
    }

    [Fact]
    public void ExistingPresetIndexIsUsedUntilAValidBaseColorIsSaved()
    {
        var settings = new StyleConfig { AccentColorIndex = 16 };
        Assert.Equal(Color.Parse("#0078D4"), AccentThemeService.ReadBaseColor(settings));
        settings.BaseAccentColor = "#12445566";
        Assert.Equal(Color.Parse("#445566"), AccentThemeService.ReadBaseColor(settings));
        settings.BaseAccentColor = "invalid";
        settings.AccentColorIndex = -10;
        Assert.Equal(Color.Parse("#486860"), AccentThemeService.ReadBaseColor(settings));
    }
}
