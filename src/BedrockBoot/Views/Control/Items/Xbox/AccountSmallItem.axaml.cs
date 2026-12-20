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
using Avalonia.Controls;
using Avalonia.Media;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Account.Microsoft;

namespace BedrockBoot.Views.Control.Items.Xbox;

public partial class AccountSmallItem : UserControl
{
    private readonly string? _avatarUrl;
    private int _requestedWidth;

    public AccountSmallItem()
    {
        InitializeComponent();
    }

    public AccountSmallItem(MsUserConfig user) : this()
    {
        AccountName.Text = user.UserName;
        _avatarUrl = user.UserIconUrl;
    }

    // ListBox rows may not have a visual parent until the flyout opens.
    internal async Task PrepareAvatarAsync(double scale)
    {
        if (string.IsNullOrEmpty(_avatarUrl)) return;
        var width = ScaledIcon.PixelWidth(AccountIcon.Width, scale, 1);
        if (_requestedWidth == width) return;
        _requestedWidth = width;
        try
        {
            var bitmap = await ImageLoader.Shared.LoadIconAsync(_avatarUrl, width);
            if (_requestedWidth != width) return;
            if (bitmap != null) AccountIcon.Background = new ImageBrush(bitmap);
            else _requestedWidth = 0;
        }
        catch (Exception ex)
        {
            if (_requestedWidth == width) _requestedWidth = 0;
            Console.WriteLine($"Failed to prepare Xbox avatar: {ex.Message}");
        }
    }
}
