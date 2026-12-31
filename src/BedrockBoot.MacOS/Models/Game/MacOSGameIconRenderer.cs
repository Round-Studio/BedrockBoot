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
using SkiaSharp;

namespace BedrockBoot.MacOS.Models.Game;

internal static class MacOSGameIconRenderer
{
    private const int HeaderSize = 40;
    // Match the launcher's 824 x 824 body on a 1024 x 1024 macOS icon canvas.
    private const float BodyRatio = 824f / 1024f;

    internal static bool TryGetDibSize(ReadOnlySpan<byte> dib, out int size)
    {
        size = 0;
        if (dib.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(dib) != HeaderSize)
            return false;

        var width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        if (width is <= 0 or > 256 || BinaryPrimitives.ReadInt32LittleEndian(dib[8..]) != 2 * width ||
            BinaryPrimitives.ReadUInt16LittleEndian(dib[12..]) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]) != 32 ||
            BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]) != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]) != 0)
            return false;

        var maskStride = ((width + 31) / 32) * 4;
        if (dib.Length != HeaderSize + width * width * 4 + maskStride * width)
            return false;

        size = width;
        return true;
    }

    internal static byte[] RenderDib(byte[] originalDib, byte[] sourceImage, bool pixelArt)
    {
        ArgumentNullException.ThrowIfNull(originalDib);
        ArgumentNullException.ThrowIfNull(sourceImage);
        if (!TryGetDibSize(originalDib, out var size))
            throw new NotSupportedException("Only square 32-bit BI_RGB icon DIBs with a 40-byte header are supported.");

        if (sourceImage.Length == 0)
            throw new InvalidDataException("The instance icon is empty.");
        using var sourceStream = new SKMemoryStream(sourceImage);
        using var codec = SKCodec.Create(sourceStream);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
            codec.Info.Width > 4096 || codec.Info.Height > 4096 ||
            (long)codec.Info.Width * codec.Info.Height > 16 * 1024 * 1024)
            throw new InvalidDataException("The instance icon has invalid or excessive image dimensions.");
        using var source = SKBitmap.Decode(codec);
        if (source is null)
            throw new InvalidDataException("The instance icon could not be decoded.");

        // Never render the original DIB: it may already contain a padded icon from an earlier launch.
        using var sourcePixels = SKImage.FromBitmap(source);
        using var rendered = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(rendered))
        {
            canvas.Clear(SKColors.Transparent);
            var bodySize = size * BodyRatio;
            var margin = (size - bodySize) / 2f;
            var body = SKRect.Create(margin, margin, bodySize, bodySize);
            var radius = bodySize * 0.22f;
            using var corners = new SKRoundRect(body, radius, radius);
            canvas.ClipRoundRect(corners, SKClipOperation.Intersect, antialias: true);

            var scale = Math.Min(bodySize / source.Width, bodySize / source.Height);
            var width = source.Width * scale;
            var height = source.Height * scale;
            var destination = SKRect.Create((size - width) / 2f, (size - height) / 2f, width, height);
            var sampling = new SKSamplingOptions(pixelArt ? SKFilterMode.Nearest : SKFilterMode.Linear,
                SKMipmapMode.None);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(sourcePixels, destination, sampling, paint);
            canvas.Flush();
        }

        // Skia composites premultiplied pixels, but an icon DIB stores straight (unpremultiplied) BGRA.
        using var straight = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var image = SKImage.FromBitmap(rendered);
        if (!image.ReadPixels(straight.Info, straight.GetPixels(), straight.RowBytes, 0, 0))
            throw new InvalidOperationException("The rendered instance icon could not be converted to straight BGRA.");

        var pixels = straight.Bytes;
        var result = new byte[originalDib.Length];
        originalDib.AsSpan(0, HeaderSize).CopyTo(result);
        var maskOffset = HeaderSize + size * size * 4;
        var maskStride = ((size + 31) / 32) * 4;
        for (var y = 0; y < size; y++)
        {
            var bottomUpRow = size - 1 - y;
            var pixelRow = HeaderSize + bottomUpRow * size * 4;
            var maskRow = maskOffset + bottomUpRow * maskStride;
            for (var x = 0; x < size; x++)
            {
                var sourceOffset = y * straight.RowBytes + x * 4;
                if (pixels[sourceOffset + 3] == 0)
                {
                    // AND masks are DWORD-aligned, bottom-up, with the leftmost pixel in the high bit.
                    result[maskRow + x / 8] |= (byte)(0x80 >> (x % 8));
                }
                else
                {
                    pixels.AsSpan(sourceOffset, 4).CopyTo(result.AsSpan(pixelRow + x * 4, 4));
                }
            }
        }

        return result;
    }
}
