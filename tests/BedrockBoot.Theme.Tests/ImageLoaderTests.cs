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

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using Round.SDK.Entity;
using BedrockBoot.Views.Control.Items.Xbox;
using BedrockBoot.Models.Helper;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace BedrockBoot.Theme.Tests;

// Headless UI tests share Application.Current and its theme resources.
[CollectionDefinition("Image loader UI", DisableParallelization = true)]
public sealed class ImageLoaderUiCollection { }

[Collection("Image loader UI")]
public class ImageLoaderTests
{
    [AvaloniaFact]
    public void HidingAccountDetailsDefaultsOffAndPersistsWhenEnabled()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"isUseMultipleUsers":true}""");
            var config = new ConfigEntity<ConfigEntry>(path);
            Assert.False(config.Data.HideAccountDetailsInSwitcher);
            config.Data.HideAccountDetailsInSwitcher = true;
            config.Save();
            var saved = new ConfigEntity<ConfigEntry>(path);
            Assert.True(saved.Data.HideAccountDetailsInSwitcher);
            Assert.True(saved.Data.IsUseMultipleUsers);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void SkinHeadsKeepNearestNeighborAtDrawTime()
    {
        var head = new Border();
        IconHelper.SetSampling(head, ImageSampling.NearestNeighbor);
        Assert.Equal(Avalonia.Media.Imaging.BitmapInterpolationMode.None,
            RenderOptions.GetBitmapInterpolationMode(head));
    }

    [Theory]
    [InlineData(24, 1, 1, 24)]
    [InlineData(24, 1.25, 1, 30)]
    [InlineData(24, 1.5, 1.25, 45)]
    [InlineData(56, 2, 1, 112)]
    public void PhysicalWidthIncludesDpiAndLayoutZoom(double width, double dpi, double zoom, int expected)
    {
        Assert.Equal(expected, ScaledIcon.PixelWidth(width, dpi, zoom));
    }

    private static MemoryStream Checkerboard()
    {
        using var image = new Image<Bgra32>(96, 48);
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
            image[x, y] = (x + y) % 2 == 0 ? new Bgra32(255, 255, 255) : new Bgra32(0, 0, 0);
        var stream = new MemoryStream();
        image.SaveAsPng(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void LanczosBlendsFineDetailWhileNearestPreservesPalette()
    {
        using var stream = Checkerboard();
        using var smooth = ImageLoader.CreateThumbnail(stream, 24, ImageSampling.Lanczos3);
        stream.Position = 0;
        using var pixel = ImageLoader.CreateThumbnail(stream, 24, ImageSampling.NearestNeighbor);
        Assert.NotNull(smooth);
        Assert.NotNull(pixel);
        Assert.Equal(12, smooth.Height);
        Assert.InRange((int)smooth[12, 6].R, 160, 210);
        Assert.True(pixel[12, 6].R is 0 or 255);
    }

    [AvaloniaFact]
    public async Task SelectorPreparesAvatarBeforeLayoutAndReusesItDuringAnimation()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var stream = Checkerboard();
            File.WriteAllBytes(path, stream.ToArray());
            var row = new AccountSmallItem(new MsUserConfig { UserIconUrl = path });
            var icon = row.FindControl<Border>("AccountIcon")!;
            Assert.Equal(0d, icon.Bounds.Width);
            await row.PrepareAvatarAsync(1.25);
            var brush = Assert.IsType<ImageBrush>(icon.Background);
            Assert.Same(await ImageLoader.Shared.LoadIconAsync(path, 45), brush.Source);

            var layout = new LayoutTransformControl { LayoutTransform = new ScaleTransform(1.25, 1.25) };
            foreach (var zoom in new[] { 0d, 0.25, 0.5, 1 })
            {
                layout.RenderTransform = new ScaleTransform(zoom, zoom);
                var refresh = row.PrepareAvatarAsync(ScaledIcon.LayoutScale(layout));
                Assert.True(refresh.IsCompletedSuccessfully);
                await refresh;
                Assert.Same(brush, icon.Background);
            }
            await row.PrepareAvatarAsync(1.5);
            Assert.Same(await ImageLoader.Shared.LoadIconAsync(path, 54),
                Assert.IsType<ImageBrush>(icon.Background).Source);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task LocalCacheSeparatesWidthsAndFilters()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var stream = Checkerboard();
            File.WriteAllBytes(path, stream.ToArray());
            using var loader = new ImageLoader();
            var first = await loader.LoadIconAsync(path, 24);
            Assert.NotNull(first);
            Assert.Same(first, await loader.LoadIconAsync(path, 24));
            Assert.NotSame(first, await loader.LoadIconAsync(path, 48));
            Assert.NotSame(first, await loader.LoadIconAsync(path, 24, ImageSampling.NearestNeighbor));
            loader.ClearMemoryCache();
            Assert.NotSame(first, await loader.LoadIconAsync(path, 24));
        }
        finally { File.Delete(path); }
    }
}
