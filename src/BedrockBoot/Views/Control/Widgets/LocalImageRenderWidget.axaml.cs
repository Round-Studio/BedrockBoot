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
using BedrockBoot.Models.Helper;

namespace BedrockBoot.Views.Control.Widgets;

public partial class LocalImageRenderWidget : UserControl
{
    private readonly ScaledIcon _icon;
    
    public static readonly StyledProperty<string?> ImageUrlProperty =
        AvaloniaProperty.Register<LocalImageRenderWidget, string?>(nameof(ImageUrl));

    public string? ImageUrl
    {
        get => GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    public LocalImageRenderWidget()
    {
        InitializeComponent();
        _icon = new ScaledIcon(ImageBox, image =>
        {
            ImageBox.Background = image == null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            NoImage.IsVisible = image == null;
        });
    }

    public LocalImageRenderWidget(string uri) : this()
    {
        ImageUrl = uri;
    }

    // 在属性发生变化时触发
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ImageUrlProperty)
            _ = Update(change.GetNewValue<string?>());
    }

    public Task Update(string? uri, ImageSampling sampling = ImageSampling.Lanczos3)
    {
        RenderOptions.SetBitmapInterpolationMode(ImageBox, sampling == ImageSampling.NearestNeighbor
            ? BitmapInterpolationMode.None : BitmapInterpolationMode.LowQuality);
        return _icon.SetAsync(uri, sampling);
    }
}
