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
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace BedrockBoot.Models.Helper;

/// <summary>Tracks the physical width of an icon, including parent layout transforms.</summary>
internal sealed class ScaledIcon
{
    private readonly Control _target;
    private readonly Action<Bitmap?> _apply;
    private readonly double? _logicalWidth;
    private LayoutTransformControl? _layout;
    private TopLevel? _root;
    private string? _uri;
    private ImageSampling _sampling;
    private int _width;
    private int _revision;

    public ScaledIcon(Control target, Action<Bitmap?> apply, double? logicalWidth = null)
    {
        _target = target;
        _apply = apply;
        _logicalWidth = logicalWidth;
        target.AttachedToVisualTree += (_, _) => Attach();
        target.DetachedFromVisualTree += (_, _) =>
        {
            if (_root != null) _root.ScalingChanged -= Refresh;
            _root = null;
            _layout = null;
            target.LayoutUpdated -= Refresh;
            _revision++;
            _width = 0;
        };
        if (target.IsAttachedToVisualTree()) Attach();
    }

    private void Attach()
    {
        _root = TopLevel.GetTopLevel(_target);
        _layout = _target.FindAncestorOfType<LayoutTransformControl>();
        if (_root != null) _root.ScalingChanged += Refresh;
        _target.LayoutUpdated += Refresh;
        Refresh(null, EventArgs.Empty);
    }

    private void Refresh(object? sender, EventArgs args) => _ = RefreshAsync();

    public Task SetAsync(string? uri, ImageSampling sampling = ImageSampling.Lanczos3)
    {
        _uri = uri;
        _sampling = sampling;
        _revision++;
        _width = 0;
        if (!string.IsNullOrEmpty(uri)) return RefreshAsync();
        _apply(null);
        return Task.CompletedTask;
    }

    internal static double LayoutScale(LayoutTransformControl? layout) =>
        Math.Abs(layout?.LayoutTransform?.Value.M11 ?? 1);

    internal static int PixelWidth(double width, double dpiScale, double layoutScale) =>
        (int)Math.Clamp(Math.Round(width * dpiScale * layoutScale, MidpointRounding.AwayFromZero), 1, 4096);

    private async Task RefreshAsync()
    {
        if (_root == null || string.IsNullOrEmpty(_uri)) return;
        var logical = _logicalWidth ?? _target.Bounds.Width;
        if (logical <= 0) return;
        // RenderTransform can be an animation, not a change of pixel density.
        var width = PixelWidth(logical, _root.RenderScaling, LayoutScale(_layout));
        if (width == _width) return;
        _width = width;
        var revision = ++_revision;
        try
        {
            var bitmap = await ImageLoader.Shared.LoadIconAsync(_uri, width, _sampling);
            if (revision == _revision) _apply(bitmap);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to display icon: {ex.Message}");
        }
    }
}
