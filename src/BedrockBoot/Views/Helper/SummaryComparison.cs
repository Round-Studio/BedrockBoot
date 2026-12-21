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
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using BedrockBoot.Models.Translate;

namespace BedrockBoot.Views.Helper;

internal static class SummaryComparison
{
    internal static async Task ShowAsync(TextBlock target, string? original, Task<string?>? translation,
        Func<bool>? canUpdate = null)
    {
        target.Text = original;
        ToolTip.SetTip(target, null);
        if (translation == null) return;

        var text = await translation;
        if (target.Text == original && McimSummaryTranslator.IsAutoTranslationEnabled && canUpdate?.Invoke() != false)
            ShowTranslation(target, original, text);
    }

    internal static void ShowTranslation(TextBlock target, string? original, string? translation)
    {
        if (string.IsNullOrWhiteSpace(translation) || string.IsNullOrWhiteSpace(original) ||
            translation.Trim() == original.Trim())
        {
            target.Text = original;
            ToolTip.SetTip(target, null);
            return;
        }

        target.Text = translation;
        // Without a background, pointer hits can pass through to the card behind the text.
        target.Background ??= Brushes.Transparent;
        ToolTip.SetTip(target, new StackPanel
        {
            MaxWidth = 800,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = translation, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Medium },
                new Separator(),
                new TextBlock { Text = original, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 }
            }
        });
    }
}
