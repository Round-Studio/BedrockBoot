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
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Views.TaskItem;

public sealed class DownloadSegmentBar : TemplatedControl
{
    private DownloadSegment[] _segments = [];
    private long _totalBytes;

    static DownloadSegmentBar()
    {
        AffectsRender<DownloadSegmentBar>(BackgroundProperty, ForegroundProperty);
    }

    internal void Update(long totalBytes, DownloadSegment[]? segments)
    {
        _totalBytes = totalBytes;
        _segments = segments ?? [];
        IsVisible = totalBytes > 0 && segments != null;
        InvalidateVisual();
    }

    internal static Rect GetBounds(DownloadSegment segment, long total, Size size)
    {
        var left = (double)segment.Start / total * size.Width;
        var right = (double)(segment.Start + segment.Length) / total * size.Width;
        return new Rect(left, 0, right - left, size.Height);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (_totalBytes <= 0 || size.Width <= 0 || size.Height <= 0) return;

        using var clip = context.PushClip(new RoundedRect(new Rect(size), size.Height / 2));
        context.DrawRectangle(Background, null, new Rect(size));
        // 同一段连续数据只画一次，避免相邻矩形的亚像素边界出现暗缝。
        for (var i = 0; i < _segments.Length; i++)
        {
            var start = _segments[i].Start;
            var end = _segments[i].Start + _segments[i].Length;
            while (i + 1 < _segments.Length && _segments[i + 1].Start <= end)
            {
                var next = _segments[++i];
                end = Math.Max(end, next.Start + next.Length);
            }

            var rect = GetBounds(new DownloadSegment(start, end - start, false), _totalBytes, size);
            context.DrawRectangle(Foreground, null, rect);
            if (!_segments[i].IsActive || end >= _totalBytes) continue;

            // 只在仍有空白的写入端显示游标。
            var tip = new Rect(Math.Max(rect.Left, rect.Right - 2), 0, 2, size.Height);
            using (context.PushOpacity(0.7))
                context.DrawRectangle(Background, null, tip);
        }
    }
}
