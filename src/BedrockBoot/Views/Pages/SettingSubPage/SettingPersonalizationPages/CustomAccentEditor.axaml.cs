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
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using BedrockBoot.Models.Style;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;

public partial class CustomAccentEditor : UserControl
{
    private bool _updating = true;

    public CustomAccentEditor()
    {
        InitializeComponent();
        Spectrum.PropertyChanged += Spectrum_OnPropertyChanged;
        AddHandler(KeyDownEvent, Editor_OnKeyDown, RoutingStrategies.Tunnel);
    }

    internal event Action<Color>? PreviewChanged;
    internal event Action<Color>? Confirmed;
    internal event Action? Canceled;
    private bool IsHsv => ColorModelSelector.SelectedIndex == 1;

    internal void Begin(Color color)
    {
        OriginalSwatch.Background = new SolidColorBrush(color);
        _updating = true;
        ConfigureChannels();
        UpdateInputs(color.ToHsv(), preview: false);
    }

    internal void FocusSpectrum() => Spectrum.Focus();

    private void Spectrum_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_updating && e.Property == ColorSpectrum.HsvColorProperty)
            UpdateInputs(Spectrum.HsvColor);
    }

    private void Hue_OnValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating)
            return;

        var hsv = Spectrum.HsvColor;
        UpdateInputs(new HsvColor(1, e.NewValue, hsv.S, hsv.V));
    }

    private void ColorModelSelector_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
            return;

        _updating = true;
        ConfigureChannels();
        UpdateInputs(Spectrum.HsvColor, preview: false, updateHex: false);
    }

    private void ConfigureChannels()
    {
        var hsv = IsHsv;
        ConfigureChannel(Channel1, Channel1Label, hsv ? "H" : "R", hsv ? 359 : 255);
        ConfigureChannel(Channel2, Channel2Label, hsv ? "S %" : "G", hsv ? 100 : 255);
        ConfigureChannel(Channel3, Channel3Label, hsv ? "V %" : "B", hsv ? 100 : 255);
    }

    private static void ConfigureChannel(NumericUpDown input, TextBlock label, string name, int maximum)
    {
        label.Text = name;
        input.Maximum = maximum;
        AutomationProperties.SetName(input, name);
    }

    private void Channel_OnValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_updating || Channel1.Value is not { } first || Channel2.Value is not { } second ||
            Channel3.Value is not { } third)
            return;

        var hsv = Spectrum.HsvColor;
        if (IsHsv)
        {
            hsv = new HsvColor(1,
                sender == Channel1 ? (double)first : hsv.H,
                sender == Channel2 ? (double)second / 100 : hsv.S,
                sender == Channel3 ? (double)third / 100 : hsv.V);
        }
        else
        {
            var changed = Color.FromRgb((byte)first, (byte)second, (byte)third).ToHsv();
            // Keep the selected hue while editing a gray or black RGB value.
            hsv = changed.S == 0 ? new HsvColor(1, hsv.H, changed.S, changed.V) : changed;
        }

        UpdateInputs(hsv);
    }

    private void HexInput_OnTextChanging(object? sender, TextChangingEventArgs e)
    {
        if (_updating)
            return;

        var hex = HexInput.Text ?? "";
        if (hex.StartsWith('#'))
            hex = hex[1..];
        Color color = default;
        var valid = hex.Length == 6 && Color.TryParse("#" + hex, out color);
        SetHexValid(valid);
        if (valid)
            UpdateInputs(color.ToHsv(), updateHex: false);
    }

    private void UpdateInputs(HsvColor hsv, bool preview = true, bool updateHex = true)
    {
        _updating = true;
        var color = hsv.ToRgb();
        try
        {
            Spectrum.HsvColor = hsv;
            Hue.Value = hsv.H;
            Channel1.Value = IsHsv ? Math.Min(359, (decimal)Math.Round(hsv.H)) : color.R;
            Channel2.Value = IsHsv ? (decimal)Math.Round(hsv.S * 100) : color.G;
            Channel3.Value = IsHsv ? (decimal)Math.Round(hsv.V * 100) : color.B;
            DraftSwatch.Background = new SolidColorBrush(color);
            if (updateHex)
            {
                HexInput.Text = AccentThemeService.Hex(color);
                SetHexValid(true);
            }
        }
        finally
        {
            _updating = false;
        }

        if (preview)
            PreviewChanged?.Invoke(color);
    }

    private void SetHexValid(bool valid)
    {
        ConfirmColor.IsEnabled = valid;
        HexInput.Classes.Set("Invalid", !valid);
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ConfirmColor.IsEnabled)
            Confirmed?.Invoke(Spectrum.HsvColor.ToRgb());
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Canceled?.Invoke();

    private void Editor_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Canceled?.Invoke();
        }
    }
}
