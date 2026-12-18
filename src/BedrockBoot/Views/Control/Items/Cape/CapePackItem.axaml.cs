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
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BedrockBoot.Models.Pack.Game.Capes;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Control.Items.Cape;

public partial class CapePackItem : UserControl
{
    private readonly CapesPackUnit _unit;
    public Action? EditAction { get; set; }
    public Action? DeleteAction { get; set; }

    public CapePackItem()
    {
        InitializeComponent();
    }
    public CapePackItem(CapesPackUnit unit):this()
    {
        _unit = unit;

        SettingExpander.Header = _unit.PackDisplayName();
        SettingExpander.Description = string.Format(I18nManager.Instance["Cape.Item.PackFileCount"], _unit.LoadCapeFile().Count);   if (!string.IsNullOrEmpty(_unit.PackIcon) && File.Exists(_unit.PackIcon))
        {
            // 解码是 CPU 密集操作，放后台线程，批量加载时避免阻塞 UI 线程导致动画卡顿
            var iconPath = _unit.PackIcon;
            _ = Task.Run(async () =>
            {
                try
                {
                    await using var stream = File.OpenRead(iconPath);
                    var bitmapIcon = new Bitmap(stream);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (IsLoaded) SettingExpander.ImageIcon = bitmapIcon;
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"读取披风包图标失败: {ex.Message}");
                }
            });
            SettingExpander.IsFontIcon = false;
        }
    }

    private void EditBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        EditAction?.Invoke();
    }

    private void DeleteBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Cape.Item.DeletePack"],
            Content = string.Format(I18nManager.Instance["Cape.Item.DeletePack.Confirm"], SettingExpander.Header),
            CloseButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Delete"],
            AccountButton = DialogButtons.PrimaryButton,
            PrimaryAction = () =>
            {
                _unit.Delete();
                _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(_unit.Instance?.VersionPath);
                DeleteAction?.Invoke();
            }
        });
    }
}