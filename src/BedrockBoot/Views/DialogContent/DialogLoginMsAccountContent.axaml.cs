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
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogLoginMsAccountContent : UserControl
{
    private string? _code;

    public DialogLoginMsAccountContent()
    {
        InitializeComponent();
    }

    public void SetCopyCode(string code, string link)
    {
        CopyAndOpenHint.IsVisible = true;
        LinkBox.IsVisible = false;
        LinkBtn.NavigateUri = new Uri(link);

        CodeCopyBtn.Content = code;
        CodeCopyBtn.IsEnabled = true;
        _code = code;
    }

    private async void CodeCopyBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (string.IsNullOrEmpty(_code) || topLevel is null || LinkBtn.NavigateUri is not { } uri) return;

        CodeCopyBtn.IsEnabled = false;
        try
        {
            if (topLevel.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(_code);

            if (!CopyAndOpenHint.IsVisible || TopLevel.GetTopLevel(this) != topLevel) return;

            await topLevel.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
        }
        finally
        {
            CodeCopyBtn.IsEnabled = true;
            CopyAndOpenHint.IsVisible = false;
            LinkBox.IsVisible = true;
        }
    }
}
