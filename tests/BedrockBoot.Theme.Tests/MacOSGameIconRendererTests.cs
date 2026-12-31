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

using System.Buffers.Binary;
using BedrockBoot.MacOS.Models.Game;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Standard.Helper;
using BedrockLauncher.Core;
using SkiaSharp;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public sealed class MacOSGameIconRendererTests
{
    private const string IconRoot = "avares://BedrockBoot/Assets/Icon/Logo/";

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(48)]
    [InlineData(128)]
    [InlineData(256)]
    public void AcceptsExact32BitDibsIncludingNonDwordWidths(int size)
    {
        Assert.True(MacOSGameIconRenderer.TryGetDibSize(Dib(size), out var actual));
        Assert.Equal(size, actual);
    }

    [Fact]
    public void RejectsUnsupportedHeadersDimensionsFormatsAndPayloadLengths()
    {
        foreach (var (offset, value) in new (int, int)[]
                 {
                     (0, 108), (4, 0), (4, -32), (4, 257), (4, int.MaxValue),
                     (8, 32), (8, -64), (8, 0), (12, 0x00200000), (12, 0x00200002),
                     (12, 0x00180001), (16, 3), (32, 1)
                 })
        {
            var invalid = Dib(32);
            BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(offset), value);
            AssertUnsupported(invalid);
        }

        var valid = Dib(32);
        foreach (var invalid in new byte[][] { [], valid[..39], valid[..40], valid[..^1], [.. valid, 0] })
            AssertUnsupported(invalid);
    }

    [Fact]
    public void RejectsUndecodableSourcesWithoutChangingTemplate()
    {
        var original = Dib(32);
        var before = original.ToArray();
        Assert.Throws<InvalidDataException>(() => MacOSGameIconRenderer.RenderDib(original, [], false));
        Assert.Throws<InvalidDataException>(() => MacOSGameIconRenderer.RenderDib(original, [1, 2, 3, 4], false));
        Assert.Equal(before, original);
    }

    [Fact]
    public void PreservesHeaderAndLengthWithTransparentMarginsAndRoundedCorners()
    {
        var original = Dib(128);
        var before = original.ToArray();
        var rendered = MacOSGameIconRenderer.RenderDib(original, Png(16, 16, (_, _) => SKColors.White), false);
        Assert.Equal(before, original);
        Assert.Equal(original.Length, rendered.Length);
        Assert.Equal(original[..40], rendered[..40]);
        Assert.Equal(SKColors.White, Pixel(rendered, 128, 64, 64));
        Assert.Equal(0, Pixel(rendered, 128, 0, 64).Alpha);
        Assert.Equal(0, Pixel(rendered, 128, 11, 64).Alpha);
        Assert.Equal(0, Pixel(rendered, 128, 13, 13).Alpha);
        Assert.Equal(255, Pixel(rendered, 128, 15, 64).Alpha);
        Assert.Equal(255, Pixel(rendered, 128, 64, 15).Alpha);

        var bodyWidth = Enumerable.Range(0, 128).Count(x => Pixel(rendered, 128, x, 64).Alpha > 0);
        Assert.InRange(bodyWidth, 102, 105); // 824 / 1024 of the canvas, with antialiased boundary pixels.
        Assert.Contains(Enumerable.Range(0, 128 * 128), i =>
            Pixel(rendered, 128, i % 128, i / 128).Alpha is > 0 and < 255);
        AssertMaskMatchesAlpha(rendered, 128);
    }

    [Fact]
    public void WritesStraightBgraWithoutDarkeningTranslucentPixels()
    {
        var rendered = MacOSGameIconRenderer.RenderDib(Dib(64),
            Png(4, 4, (_, _) => new SKColor(255, 64, 0, 128)), false);
        var center = Pixel(rendered, 64, 32, 32);
        Assert.Equal(255, center.Red);
        Assert.InRange((int)center.Green, 63, 65);
        Assert.Equal(0, center.Blue);
        Assert.Equal(128, center.Alpha);
        var offset = 40 + ((64 - 1 - 32) * 64 + 32) * 4;
        Assert.Equal(center.Blue, rendered[offset]);
        Assert.Equal(center.Green, rendered[offset + 1]);
        Assert.Equal(center.Red, rendered[offset + 2]);
        Assert.Equal(center.Alpha, rendered[offset + 3]);
        AssertMaskMatchesAlpha(rendered, 64);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(48)]
    public void EncodesBottomUpPixelsAndMsbFirstDwordAlignedAndMask(int size)
    {
        var source = Png(16, 16, (x, y) => y >= 8 ? SKColors.Transparent :
            x < 8 ? SKColors.Red : SKColors.Blue);
        var rendered = MacOSGameIconRenderer.RenderDib(Dib(size), source, true);
        Assert.Equal(SKColors.Red, Pixel(rendered, size, size / 3, size / 3));
        Assert.Equal(SKColors.Blue, Pixel(rendered, size, size * 2 / 3, size / 3));
        Assert.Equal(0, Pixel(rendered, size, size / 3, size * 2 / 3).Alpha);
        AssertMaskMatchesAlpha(rendered, size);
    }

    [Fact]
    public void KeepsFullyTransparentSourceTransparent()
    {
        const int size = 33;
        var rendered = MacOSGameIconRenderer.RenderDib(Dib(size),
            Png(3, 5, (_, _) => SKColors.Transparent), false);
        Assert.All(rendered[40..(40 + size * size * 4)], value => Assert.Equal(0, value));
        AssertMaskMatchesAlpha(rendered, size);
    }

    [Theory]
    [InlineData(40, 20)]
    [InlineData(20, 40)]
    public void FitsWideAndTallSourcesWithoutStretchingOrCropping(int sourceWidth, int sourceHeight)
    {
        const int size = 128;
        var rendered = MacOSGameIconRenderer.RenderDib(Dib(size),
            Png(sourceWidth, sourceHeight, (_, _) => SKColors.White), false);
        var occupied = (from y in Enumerable.Range(0, size)
            from x in Enumerable.Range(0, size)
            where Pixel(rendered, size, x, y).Alpha > 0
            select (X: x, Y: y)).ToArray();
        var width = occupied.Max(p => p.X) - occupied.Min(p => p.X) + 1;
        var height = occupied.Max(p => p.Y) - occupied.Min(p => p.Y) + 1;
        var ratio = (double)sourceWidth / sourceHeight;
        Assert.InRange((double)width / height, ratio * 0.95, ratio * 1.05);
        Assert.InRange((occupied.Min(p => p.X) + occupied.Max(p => p.X)) / 2.0, 63, 64);
        Assert.InRange((occupied.Min(p => p.Y) + occupied.Max(p => p.Y)) / 2.0, 63, 64);
        Assert.Equal(SKColors.White, Pixel(rendered, size, size / 2, size / 2));
        Assert.Equal(0, sourceWidth > sourceHeight
            ? Pixel(rendered, size, size / 2, size / 5).Alpha
            : Pixel(rendered, size, size / 5, size / 2).Alpha);
    }

    [Fact]
    public void NearestPreservesPixelArtPaletteWhileLinearBlends()
    {
        var source = Png(2, 2, (x, y) => (x + y) % 2 == 0 ? SKColors.White : SKColors.Black);
        var nearest = MacOSGameIconRenderer.RenderDib(Dib(64), source, true);
        var linear = MacOSGameIconRenderer.RenderDib(Dib(64), source, false);
        var nearestColors = (from y in Enumerable.Range(16, 32)
            from x in Enumerable.Range(16, 32)
            select Pixel(nearest, 64, x, y)).ToArray();
        Assert.All(nearestColors, color =>
        {
            Assert.Equal(255, color.Alpha);
            Assert.True(color == SKColors.White || color == SKColors.Black);
        });
        Assert.Contains(SKColors.White, nearestColors);
        Assert.Contains(SKColors.Black, nearestColors);
        Assert.InRange((int)Pixel(linear, 64, 32, 20).Red, 1, 254);
    }

    [Fact]
    public void AlwaysUsesSourceRatherThanAccumulatingPaddingFromPreviousDib()
    {
        var source = Png(8, 8, (_, _) => SKColors.Red);
        var first = MacOSGameIconRenderer.RenderDib(Dib(64), source, true);
        var second = MacOSGameIconRenderer.RenderDib(first, source, true);
        Assert.Equal(first, second);
        var changed = MacOSGameIconRenderer.RenderDib(first, Png(8, 8, (_, _) => SKColors.Blue), true);
        Assert.Equal(SKColors.Blue, Pixel(changed, 64, 32, 32));
        Assert.Equal(Pixel(first, 64, 7, 32).Alpha, Pixel(changed, 64, 7, 32).Alpha);
    }

    [Theory]
    [InlineData(MinecraftGameTypeVersion.Release, "Grass.png")]
    [InlineData(MinecraftGameTypeVersion.Preview, "GrassScript.png")]
    [InlineData(MinecraftGameTypeVersion.Beta, "GrassScript.png")]
    public void ResolvesReleaseAndPreviewDefaultsAndEmptyCustomFallbacks(MinecraftGameTypeVersion type, string file)
    {
        var config = Config(GameIconType.Default, type);
        Assert.Equal(IconRoot + file, InstanceIconHelper.GetIconUrl(config));
        config.Info.GameIconType = GameIconType.Customization;
        foreach (var path in new string?[] { null, "" })
        {
            config.Info.GameIconPath = path!;
            Assert.Equal(IconRoot + file, InstanceIconHelper.GetIconUrl(config));
        }
        config.Info.GameIconType = (GameIconType)(-1);
        Assert.Equal(IconRoot + file, InstanceIconHelper.GetIconUrl(config));
        config.Info.GameIconType = GameIconType.Customization;
        config.Info.GameIconPath = "/custom.png";
        Assert.Equal(IconRoot + file, InstanceIconHelper.GetDefaultIconUrl(config));
        Assert.Equal("/custom.png", config.Info.GameIconPath);
    }

    [Theory]
    [InlineData(GameIconType.Grass, "Grass.png", true)]
    [InlineData(GameIconType.GrassScript, "GrassScript.png", true)]
    [InlineData(GameIconType.Worktable, "Worktable.png", true)]
    [InlineData(GameIconType.Stone, "Stone.png", true)]
    [InlineData(GameIconType.EndlandStone, "EndlandStone.png", true)]
    [InlineData(GameIconType.Cs2, "Cs2.png", false)]
    [InlineData(GameIconType.Falcons, "Falcons.png", false)]
    public void KeepsEveryBuiltInMappingAndUiPixelArtClassification(GameIconType type, string file, bool pixelArt)
    {
        foreach (var version in new[] { MinecraftGameTypeVersion.Release, MinecraftGameTypeVersion.Preview })
        {
            var config = Config(type, version);
            var uri = InstanceIconHelper.GetIconUrl(config);
            Assert.Equal(IconRoot + file, uri);
            Assert.Equal(pixelArt, InstanceIconHelper.IsPixelArt(uri));
        }
    }

    [Theory]
    [InlineData("/Users/example/Grass.png")]
    [InlineData("file:///Users/example/icon.png")]
    [InlineData("https://example.invalid/icon.png")]
    [InlineData(" ")]
    public void PreservesNonemptyCustomPathsWithoutGuessingPixelArtFromFileName(string path)
    {
        var config = Config(GameIconType.Customization, MinecraftGameTypeVersion.Release);
        config.Info.GameIconPath = path;
        Assert.Equal(path, InstanceIconHelper.GetIconUrl(config));
        Assert.False(InstanceIconHelper.IsPixelArt(path));
    }

    private static VersionConfig Config(GameIconType icon, MinecraftGameTypeVersion type) => new()
    {
        Info = new VersionConfig.VersionInfo { GameIconType = icon, VersionType = type }
    };

    private static void AssertUnsupported(byte[] invalid)
    {
        Assert.False(MacOSGameIconRenderer.TryGetDibSize(invalid, out var size));
        Assert.Equal(0, size);
        Assert.Throws<NotSupportedException>(() => MacOSGameIconRenderer.RenderDib(invalid, [], false));
    }

    private static byte[] Dib(int size)
    {
        var result = new byte[40 + size * size * 4 + ((size + 31) / 32) * 4 * size];
        BinaryPrimitives.WriteInt32LittleEndian(result, 40);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), size);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), size * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(14), 32);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20), size * size * 4);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(24), 1200);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(28), 1300);
        result.AsSpan(40).Fill(0xa5);
        return result;
    }

    private static byte[] Png(int width, int height, Func<int, int, SKColor> color)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            bitmap.SetPixel(x, y, color(x, y));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKColor Pixel(byte[] dib, int size, int x, int y)
    {
        var offset = 40 + ((size - 1 - y) * size + x) * 4;
        return new SKColor(dib[offset + 2], dib[offset + 1], dib[offset], dib[offset + 3]);
    }

    private static void AssertMaskMatchesAlpha(byte[] dib, int size)
    {
        var maskOffset = 40 + size * size * 4;
        var maskStride = ((size + 31) / 32) * 4;
        for (var row = 0; row < size; row++)
        {
            for (var x = 0; x < size; x++)
            {
                var alpha = dib[40 + (row * size + x) * 4 + 3];
                var bit = (dib[maskOffset + row * maskStride + x / 8] & (0x80 >> (x % 8))) != 0;
                Assert.Equal(alpha == 0, bit);
                if (alpha == 0)
                    Assert.Equal(new byte[4], dib[(40 + (row * size + x) * 4)..(44 + (row * size + x) * 4)]);
            }
            for (var bit = size; bit < maskStride * 8; bit++)
                Assert.Equal(0, dib[maskOffset + row * maskStride + bit / 8] & (0x80 >> (bit % 8)));
        }
    }
}
