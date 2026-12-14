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
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;

namespace BedrockBoot.Views.Control.Items.Instance.Mods;

/// <summary>
///     确认更新对话框里的单条模组项：来源图标 + 模组名 + 版本变化，右侧开关控制是否更新。
/// </summary>
public partial class LeviModUpdateItem : UserControl
{
    private readonly ImageLoader _imageLoader = new();

    public LeviModUpdateItem()
    {
        InitializeComponent();
    }

    public LeviModUpdateItem(ModUpdateInfo info) : this()
    {
        ModName.Text = info.LocalName;
        VersionDesc.Text = string.Format(
            I18nManager.Instance["Dialog.ModUpdate.Confirm.ExpanderDesc"],
            info.LocalVersion, info.RemoteVersion);

        UpdateSwitch.IsChecked = info.IsSelectedForUpdate;
        UpdateSwitch.IsCheckedChanged += (_, _) =>
            info.IsSelectedForUpdate = UpdateSwitch.IsChecked == true;

        // 远端 logo 异步拉取（ImageLoader 自带内存/磁盘缓存）；失败保持默认字形图标
        _ = LoadIconAsync(info);
    }

    private async Task LoadIconAsync(ModUpdateInfo info)
    {
        var logo = info.Matched?.Logo;
        if (string.IsNullOrWhiteSpace(logo)) return;

        try
        {
            var bitmap = await _imageLoader.LoadIconAsync(logo, 64);
            if (bitmap == null) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Card.IsFontIcon = false;
                Card.ImageIcon = bitmap;
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"拉取模组图标失败 {info.LocalName}: {ex.Message}");
        }
    }

    protected override void OnUnloaded(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _imageLoader.Dispose();
    }
}
