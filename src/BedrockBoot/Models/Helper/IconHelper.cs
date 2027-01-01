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

using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Helper;

namespace BedrockBoot.Models.Helper;

public class IconHelper
{
    internal static void SetSampling(Control target, ImageSampling sampling) =>
        RenderOptions.SetBitmapInterpolationMode(target, sampling == ImageSampling.NearestNeighbor
            ? BitmapInterpolationMode.None : BitmapInterpolationMode.LowQuality);

    public static Task<Bitmap?> LoadGameIconAsync(ImageLoader loader, Control target, string uri, int? width = null)
    {
        var pixelArt = InstanceIconHelper.IsPixelArt(uri);
        var sampling = pixelArt ? ImageSampling.NearestNeighbor : ImageSampling.Lanczos3;
        SetSampling(target, sampling);
        // Keep the original pixel grid until the final draw.
        return loader.LoadIconAsync(uri, pixelArt ? null : width, sampling);
    }

    public static string GetGameIconUrl(VersionConfig conf) => InstanceIconHelper.GetIconUrl(conf);
}