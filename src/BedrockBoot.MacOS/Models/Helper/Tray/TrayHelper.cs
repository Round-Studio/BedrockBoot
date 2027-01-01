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
using Avalonia.Platform;
using Avalonia.Threading;
using BedrockBoot.MacOS.Models.Helper.Notice;
using BedrockBoot.Standard.Interface.Platform;

namespace BedrockBoot.MacOS.Models.Helper.Tray;

public class TrayHelper : ITrayService
{
    private TrayIcon? _trayIcon;
    private IReadOnlyList<TrayMenuItem> _menuItems = [];

    public void Initialize()
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (_trayIcon != null) return;

                var app = Application.Current;
                if (app == null) return;

                var menu = BuildNativeMenu(_menuItems);
                var trayIcon = new TrayIcon
                {
                    ToolTipText = "BedrockBoot",
                    Menu = menu,
                    IsVisible = true
                };

                try
                {
                    using var iconStream = AssetLoader.Open(
                        new Uri("avares://BedrockBoot/Assets/Icon/macOS/BedrockBoot.Icon.macOS.128.png"));
                    trayIcon.Icon = new WindowIcon(iconStream);
                }
                catch
                {
                    // best effort: fall back to system default icon if asset is unavailable
                }

                var icons = TrayIcon.GetIcons(app) ?? new TrayIcons();
                icons.Add(trayIcon);
                TrayIcon.SetIcons(app, icons);
                _trayIcon = trayIcon;
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"[macOS Tray] 初始化失败: {ex.Message}");
            }
        });
    }

    public void SetMenuItems(IReadOnlyList<TrayMenuItem> items)
    {
        _menuItems = items ?? [];
        if (_trayIcon == null) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_trayIcon != null)
                _trayIcon.Menu = BuildNativeMenu(_menuItems);
        });
    }

    public void ShowNotification(string title, string message)
    {
        NoticeHelper.SentNotice(title, message);
    }

    private static NativeMenu BuildNativeMenu(IReadOnlyList<TrayMenuItem> items)
    {
        var menu = new NativeMenu();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                continue;
            }

            var nativeItem = new NativeMenuItem(item.Text ?? string.Empty);
            if (item.OnClick is { } callback)
                nativeItem.Click += (_, _) => Task.Run(callback);
            menu.Items.Add(nativeItem);
        }
        return menu;
    }
}
