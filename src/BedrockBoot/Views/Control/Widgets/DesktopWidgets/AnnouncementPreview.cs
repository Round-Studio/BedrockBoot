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
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using BedrockBoot.Models.Announcements;

namespace BedrockBoot.Views.Control.Widgets.DesktopWidgets;

// A short line ending in a hard break can fit completely even though more lines
// are hidden. Measure one extra line and reserve space for an explicit ellipsis.
public sealed class AnnouncementPreview : Decorator
{
    private string _source = "";
    private bool _formatted;
    private bool _trimmed;

    public void SetText(string text, bool formatted = false)
    {
        _source = text.ReplaceLineEndings("\n");
        _formatted = formatted;
        Restore((TextBlock)Child!);
    }

    private void Restore(TextBlock block)
    {
        if (_formatted) AnnouncementDialogs.SetPreview(block, _source);
        else block.Text = _source;
        _trimmed = false;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not TextBlock block || availableSize.Width <= 0 || availableSize.Height <= 0)
            return default;

        if (_trimmed) Restore(block);
        var height = Math.Min(availableSize.Height, MaxHeight);
        var limit = double.IsFinite(height) ? Math.Max(1, (int)Math.Floor(height / block.LineHeight)) : int.MaxValue;
        block.MaxLines = limit == int.MaxValue ? 0 : limit + 1;
        var constraint = new Size(availableSize.Width, double.PositiveInfinity);
        block.Measure(constraint);
        var lines = block.TextLayout.TextLines;
        if (lines.Count > limit)
        {
            var end = lines[limit].FirstTextSourceIndex;
            if (_formatted)
            {
                var runs = block.Inlines!;
                for (var i = 0; i < runs.Count; i++)
                {
                    var run = (Run)runs[i];
                    var text = run.Text ?? "";
                    if (end >= text.Length)
                    {
                        end -= text.Length;
                        continue;
                    }
                    run.Text = text[..end];
                    while (runs.Count > i + 1) runs.RemoveAt(runs.Count - 1);
                    break;
                }
                runs.Add(new Run("…"));
            }
            else block.Text = _source[..end].TrimEnd() + "…";
            _trimmed = true;
            block.Measure(constraint);

            // When the last line is full, remove whole text elements (including emoji)
            // until the ellipsis fits alongside the remaining text.
            while (block.TextLayout.TextLines.Count > limit)
            {
                if (_formatted)
                {
                    var runs = block.Inlines!;
                    if (runs.Count < 2) break;
                    var run = (Run)runs[^2];
                    var text = run.Text ?? "";
                    var shorter = DropLast(text);
                    if (shorter.Length == 0) runs.RemoveAt(runs.Count - 2);
                    else run.Text = shorter;
                }
                else
                {
                    if (block.Text!.Length <= 1) break;
                    block.Text = DropLast(block.Text[..^1]) + "…";
                }
                block.Measure(constraint);
            }
        }
        return block.DesiredSize;
    }

    private static string DropLast(string text) =>
        text.Length == 0 ? "" : text[..StringInfo.ParseCombiningCharacters(text)[^1]];
}
