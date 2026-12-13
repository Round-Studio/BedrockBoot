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
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum.Config;
using OnePointUI.Avalonia.Style.Core;
using OnePointUI.Avalonia.Styling.Effect;
using Round.SDK.Entity;

namespace BedrockBoot.Models.Style;

internal sealed class AccentThemeService
{
    private const int RecentColorLimit = 5;

    private readonly Application _app;
    private readonly ConfigEntity<ConfigEntry> _config;
    private readonly ResourceDictionary _accentResources = new();
    private bool _appliedAdaptiveColors;
    private (Color Color, ThemeModelEnum Theme)? _themePack;
    private Color? _preview;

    public AccentThemeService(Application app, ConfigEntity<ConfigEntry> config)
    {
        _app = app;
        _config = config;
        RecentColors = ReadRecentColors(Settings);
        if (_app.PlatformSettings is { } platform)
            platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(Apply);
    }

    private StyleConfig Settings => _config.Data.StyleConfig;

    public ThemeModelEnum Mode => Settings.LightThemeType;
    public bool UsesSystemAccent => Settings.UseSystemAccentColor;
    public bool UsesAdaptiveColors => Settings.UseAdaptiveAccentColors;

    public Color BaseColor => ReadBaseColor(Settings);
    public IReadOnlyList<string> RecentColors { get; private set; }
    public Color CurrentColor { get; private set; }
    public ThemeModelEnum EffectiveMode { get; private set; }
    public event Action? Changed;

    internal static Color ReadBaseColor(StyleConfig settings)
    {
        if (Color.TryParse(settings.BaseAccentColor ?? "", out var color))
            return Color.FromRgb(color.R, color.G, color.B);

        var index = settings.AccentColorIndex;
        return Color.Parse(index >= 0 && index < AccentColor.Colors.Count ? AccentColor.Colors[index] : "#486860");
    }

    private static IReadOnlyList<string> ReadRecentColors(StyleConfig settings)
    {
        var colors = (settings.RecentAccentColors ?? [])
            .Select(hex => Color.TryParse(hex, out var color) ? Hex(color) : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Take(RecentColorLimit)
            .ToArray();

        if (colors.Length == 0 && Color.TryParse(settings.BaseAccentColor ?? "", out var baseColor))
            return [Hex(baseColor)];

        return colors;
    }

    public static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public void Commit(Color color)
    {
        var hex = Hex(color);
        var colors = RecentColors.Where(recent => recent != hex).Prepend(hex).Take(RecentColorLimit).ToList();
        Settings.BaseAccentColor = hex;
        Settings.RecentAccentColors = colors;
        RecentColors = colors;
        Settings.UseSystemAccentColor = false;
        _config.Save();
        Preview(null);
    }

    public void SetMode(ThemeModelEnum mode)
    {
        Settings.LightThemeType = mode;
        _config.Save();
        Apply();
    }

    public void SetSystemAccent(bool enabled)
    {
        Settings.UseSystemAccentColor = enabled;
        _config.Save();
        Apply();
    }

    public void SetAdaptiveColors(bool enabled)
    {
        Settings.UseAdaptiveAccentColors = enabled;
        _config.Save();
        Apply();
    }

    public void Preview(Color? color)
    {
        _preview = color;
        Apply();
    }

    public void SetThemePack(string? color, ThemeModelEnum mode = ThemeModelEnum.Dark)
    {
        _themePack = Color.TryParse(color ?? "", out var parsed) ? (parsed, mode) : null;
        Apply();
    }

    public void Apply()
    {
        var platform = _app.PlatformSettings?.GetColorValues();
        var mode = _themePack?.Theme ?? Settings.LightThemeType;
        var dark = mode != ThemeModelEnum.Light &&
                   (mode != ThemeModelEnum.System || platform?.ThemeVariant != PlatformThemeVariant.Light);
        var theme = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var systemColor = Settings.UseSystemAccentColor ? platform?.AccentColor1 : null;
        var color = _preview ?? _themePack?.Color ??
                    (systemColor is { A: > 0 } ? systemColor.Value : BaseColor);
        color = Color.FromRgb(color.R, color.G, color.B);

        var appResources = _app.Resources;
        var switchedToLegacy = _appliedAdaptiveColors && !UsesAdaptiveColors;
        ThemeManager.AccentColor = color;
        if (_app.RequestedThemeVariant != theme || switchedToLegacy)
            ThemeManager.Instance.SetThemeModel(theme);

        if (UsesAdaptiveColors)
        {
            SkiaEffect.UpdateColor();
            AccentResources.Apply(_accentResources, AccentPalette.Create(color), dark);
            foreach (var resource in _accentResources)
                if (!appResources.TryGetValue(resource.Key, out var current) || !Equals(current, resource.Value))
                    appResources[resource.Key] = resource.Value;

        }
        else
        {
            ThemeManager.Instance.SetAccentColor(color);
            if (switchedToLegacy)
            {
                foreach (var resource in _accentResources)
                {
                    if (appResources.TryGetValue(resource.Key, out var current) && ReferenceEquals(current, resource.Value))
                        appResources.Remove(resource.Key);
                }
            }
            appResources["AccentTextBrush"] = appResources["AccentBackgroundBrush"];
        }

        appResources["InstanceVersionLabelBrush"] =
            appResources[UsesAdaptiveColors ? "AccentVersionLabelBrush" : "AccentSubtleBrush"];
        appResources["AccentWhiteTextBrush"] = UsesAdaptiveColors ? appResources["AccentForegroundBrush"] : Brushes.White;
        appResources["CrashAccentCriticalTextBrush"] =
            appResources[UsesAdaptiveColors ? "AccentForegroundBrush" : "SystemFillColorCriticalBrush"];
        appResources["CrashAccentCautionTextBrush"] =
            appResources[UsesAdaptiveColors ? "AccentForegroundBrush" : "SystemFillColorCautionBrush"];

        appResources["UseAdaptiveAccentColors"] = _appliedAdaptiveColors = UsesAdaptiveColors;
        CurrentColor = color;
        EffectiveMode = dark ? ThemeModelEnum.Dark : ThemeModelEnum.Light;
        Changed?.Invoke();
    }
}
