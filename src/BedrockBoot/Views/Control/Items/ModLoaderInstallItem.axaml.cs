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

using Avalonia.Controls;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Standard.Interface.ModLoader;

namespace BedrockBoot.Views.Control.Items;

public partial class ModLoaderInstallItem : UserControl
{
    public ModLoaderInstallItem()
    {
        InitializeComponent();
    }

    public ModLoaderInstallItem(IModsLoader loaderInstance) : this()
    {
        LoaderDesc.Text = loaderInstance.InstallDescription;
        LoaderName.Text = loaderInstance.InstallName;
        ImageRenderWidget.Update(loaderInstance.InstallIconUri);
        if (loaderInstance is PreLoadNet)
        {
            VersionLabel.Text = I18nManager.Instance["Dialog.GameInstallInfo.VanillaLoaderOnly"];
            VersionLabel.IsVisible = true;
        }
    }

    internal void ShowVersion(ComboBox versions, string unavailableText)
    {
        if (versions.ItemCount == 0)
        {
            ImageRenderWidget.Opacity = LoaderName.Opacity = 0.55;
            LoaderDesc.Opacity = 0.45;
            UnavailableLabel.Text = unavailableText;
            UnavailableLabel.IsVisible = true;
            return;
        }

        VersionLabel.IsVisible = true;
        VersionLabel.Text = versions.SelectedItem as string ?? string.Empty;
        versions.SelectionChanged += (_, _) => VersionLabel.Text = versions.SelectedItem as string ?? string.Empty;
    }
}
