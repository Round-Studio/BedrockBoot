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
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum;

namespace BedrockBoot.Views.Control.Items;

public partial class InstanceFolderButton : Button
{
    public Func<VersionConfig?>? ResolveInstance { get; set; }
    protected override Type StyleKeyOverride => typeof(Button);

    public InstanceFolderButton() => InitializeComponent();

    private void Open(Func<VersionConfig, string> folder)
    {
        if (ResolveInstance?.Invoke() is { } config)
            PlatformCore.OpenFolder!.Open(folder(config));
    }

    private void MenuOpenFolder_OnClick(object? sender, RoutedEventArgs e) => Open(config => config.VersionPath!);
    private void MenuOpenConfigFolder_OnClick(object? sender, RoutedEventArgs e) => Open(config => Path.Combine(config.VersionPath!, "config"));

    private void MenuOpenSkinFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.SkinPackFolder));

    private void MenuOpenBehaviorFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.BehaviorPackFolder));

    private void MenuOpenResourceFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.ResourcePackFolder));

    private void MenuOpenSkinDevFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.DevelopSkinPackFolder));

    private void MenuOpenBehaviorDevFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.DevelopBehaviorPackFolder));

    private void MenuOpenResourceDevFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.DevelopResourcePackFolder));
}
