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
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Core.Models;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogProxyAddressContent : UserControl
{
    private readonly Func<string, bool>? _trySave;

    public DialogProxyAddressContent()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ProxyAddressBox.Focus();
            ProxyAddressBox.SelectAll();
        };
    }

    public DialogProxyAddressContent(string? address, Func<string, bool> trySave) : this()
    {
        _trySave = trySave;
        ProxyAddressBox.Text = address;
    }

    private void ProxyAddressBox_OnTextChanging(object? sender, TextChangingEventArgs e)
    {
        ErrorText.IsVisible = false;
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!LauncherHttp.TryParseProxyAddress(ProxyAddressBox.Text, out var endpoint))
            ErrorText.Text = I18nManager.Instance["Settings.Download.Proxy.Invalid"];
        else if (_trySave?.Invoke(endpoint!.GetLeftPart(UriPartial.Authority)) != true)
            ErrorText.Text = I18nManager.Instance["Settings.Download.Proxy.SaveFailed"];
        else
        {
            _ = DialogHost.Close();
            return;
        }

        ErrorText.IsVisible = true;
        ProxyAddressBox.Focus();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        _ = DialogHost.Close();
    }
}
