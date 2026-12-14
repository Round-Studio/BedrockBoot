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

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using BedrockBoot.Core.Global;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;

public partial class UniversalUrlScheme : ISettingPage
{
    public UniversalUrlScheme()
    {
        InitializeComponent();
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "Setting.Universal.Breadcrumb.Root",
                ItemClickAction = info =>
                    MainSettingPage.NavigateTo(new SettingUniversal())
            },
            new()
            {
                ItemName = "Settings.Universal.UrlProtocol.Entry.Title"
            }
        };
        UseUrlProtocol.IsChecked = GlobalModel.Config.Data.IsUrlProtocolEnabled;
        LLUseUrlProtocol.IsChecked = GlobalModel.Config.Data.IsLeviLauncherProtocolEnabled;

        IsEdit = true;
    }

    private void UseUrlProtocol_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!IsEdit)
            return;

        var enabled = UseUrlProtocol.IsChecked ?? false;
        GlobalModel.Config.Data.IsUrlProtocolEnabled = enabled;
        GlobalModel.Config.Save();

        ApplyScheme(new Service.Protocol.Schemes.BedrockbootScheme(), enabled);
    }

    private void LLUseUrlProtocol_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!IsEdit)
            return;

        var enabled = LLUseUrlProtocol.IsChecked ?? false;
        GlobalModel.Config.Data.IsLeviLauncherProtocolEnabled = enabled;
        GlobalModel.Config.Save();

        ApplyScheme(new Service.Protocol.Schemes.LeviLauncherScheme(), enabled);
    }

    private static void ApplyScheme(Service.Protocol.IUrlScheme scheme, bool enabled)
    {
        if (enabled)
            Service.Protocol.UrlSchemeRegistry.Register(scheme);
        else
            Service.Protocol.UrlSchemeRegistry.Unregister(scheme);
    }
}