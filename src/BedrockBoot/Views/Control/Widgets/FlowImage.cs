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
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BedrockBoot.Models.Helper;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;

namespace BedrockBoot.Views.Control.Widgets;

/// <summary>
///     描述渲染用的异步图片：按 URL 懒加载，加载完成后
///     在不超过容器宽度与高度上限的前提下按原始宽高比定尺寸，绝不拉伸变形。
/// </summary>
public class FlowImage : Border
{
    public static readonly StyledProperty<string?> ImageUrlProperty =
        AvaloniaProperty.Register<FlowImage, string?>(nameof(ImageUrl));

    /// <summary>显示高度上限；超出后按比例缩小。</summary>
    public static readonly StyledProperty<double> MaxDisplayHeightProperty =
        AvaloniaProperty.Register<FlowImage, double>(nameof(MaxDisplayHeight), 380.0);

    /// <summary>显示宽度占容器的百分比上限（0 = 不限制）；对应 HTML 的 width:N% 图片。</summary>
    public static readonly StyledProperty<double> MaxDisplayWidthPercentProperty =
        AvaloniaProperty.Register<FlowImage, double>(nameof(MaxDisplayWidthPercent), 0.0);

    public double? DocumentWidth { get; init; }
    public double? DocumentHeight { get; init; }

    private readonly Image _image;
    private readonly FontIcon _placeholder;
    private Bitmap? _bitmap;
    private bool _loadStarted;

    public FlowImage()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        CornerRadius = new CornerRadius(6);
        ClipToBounds = true;
        if (Application.Current?.Resources is { } resources)
            this.Bind(BackgroundProperty, resources.GetResourceObservable("PrimarySubtleBackgroundBrush"));

        _placeholder = new FontIcon
        {
            Glyph = "\uE91B",
            FontSize = 24,
            Opacity = 0.5,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };

        _image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
        };

        Child = new Grid
        {
            Children = { _placeholder, _image }
        };
    }

    public FlowImage(string url) : this()
    {
        ImageUrl = url;
    }

    public string? ImageUrl
    {
        get => GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    public double MaxDisplayHeight
    {
        get => GetValue(MaxDisplayHeightProperty);
        set => SetValue(MaxDisplayHeightProperty, value);
    }

    public double MaxDisplayWidthPercent
    {
        get => GetValue(MaxDisplayWidthPercentProperty);
        set => SetValue(MaxDisplayWidthPercentProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ImageUrlProperty && !string.IsNullOrEmpty(ImageUrl))
            _ = LoadAsync();
    }

    protected override void OnLoaded(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (ImageUrl != null && !_loadStarted) _ = LoadAsync();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_bitmap == null) return base.MeasureOverride(availableSize);

        var natural = _bitmap.Size;
        var requestedScale = DocumentWidth.HasValue || DocumentHeight.HasValue
            ? Math.Min((DocumentWidth ?? double.PositiveInfinity) / natural.Width,
                (DocumentHeight ?? double.PositiveInfinity) / natural.Height)
            : 1.0;
        var limit = availableSize.Width;
        if (MaxDisplayWidthPercent > 0)
            limit *= Math.Min(MaxDisplayWidthPercent, 100) / 100;
        var scale = Math.Min(requestedScale, Math.Min(limit / natural.Width, MaxDisplayHeight / natural.Height));
        var size = new Size(natural.Width * scale, natural.Height * scale);
        base.MeasureOverride(size);
        return size;
    }

    private async Task LoadAsync()
    {
        if (_loadStarted) return;
        _loadStarted = true;

        var url = ImageUrl;
        try
        {
            var bitmap = await ImageLoader.Shared.LoadIconAsync(url!, 1200);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!ReferenceEquals(ImageUrl, url) || bitmap == null) return;

                _bitmap = bitmap;
                _image.Source = bitmap;
                _placeholder.IsVisible = false;
                Background = null;
                InvalidateMeasure();
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Failed to load description image: {url} - {ex.Message}");
        }
    }
}
