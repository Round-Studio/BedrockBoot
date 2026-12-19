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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Xbox.Cape;

namespace BedrockBoot.Views.Control.Items.Xbox.Capes;

public partial class CapeItem : UserControl
{
    private readonly Models.Pack.Xbox.Cape.Cape _cape;

    public CapeItem()
    {
        InitializeComponent();
    }

    public CapeItem(Models.Pack.Xbox.Cape.Cape cape) : this()
    {
        _cape = cape;

        _ = CapeImage.Update(cape.Thumbnail, ImageSampling.NearestNeighbor);
        CapeName.Text = cape.Title;
    }
}