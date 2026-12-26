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
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Integration;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockLauncher.Core;
using HostDialog = OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog.DialogContent;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogMakeIntegrationPackConfigContent : UserControl
{
    public DialogMakeIntegrationPackConfigContent()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Validate();
        PackName.TextChanged += (_, _) => Validate();
        PackVersion.TextChanged += (_, _) => Validate();
        Licence.TextChanged += (_, _) => Validate();
        RequireLicence.IsCheckedChanged += (_, _) => Validate();
    }

    internal DialogMakeIntegrationPackConfigContent(VersionConfig instance) : this()
    {
        PackName.Text = instance.Info.VersionName;
        var instanceIcon = IconHelper.GetGameIconUrl(instance);
        IconFile.TextChanged += (_, _) => _ = UpdateIconAsync(instanceIcon);
        _ = UpdateIconAsync(instanceIcon);
        if (instance.Info.BuildType != MinecraftBuildTypeVersion.GDK) return;
        var users = IsolationCore.GetInstanceUsers(instance).Where(u => u != "Shared");
        var items = GdkUserFolderHelper.GetItems(instance, users);
        if (items.Count == 0) return;
        UserPanel.IsVisible = true;
        SourceUser.Items.Add(I18nManager.Instance["Integration.AllUsers"]);
        foreach (var item in items) SourceUser.Items.Add(item);
        SourceUser.SelectedIndex = 1;
    }

    private async System.Threading.Tasks.Task UpdateIconAsync(string fallback)
    {
        var path = IconFile.Text?.Trim();
        var icon = string.IsNullOrWhiteSpace(path) ? fallback : path;
        if (!icon.StartsWith("avares://", StringComparison.OrdinalIgnoreCase) && !File.Exists(icon))
        {
            IconPreview.Source = null;
            return;
        }
        var image = await IconHelper.LoadGameIconAsync(ImageLoader.Shared, IconPreview, icon, 64);
        if (IconFile.Text?.Trim() == path) IconPreview.Source = image;
    }

    private bool Validate()
    {
        var error = string.IsNullOrWhiteSpace(PackName.Text) ? "Dialog.MakePack.Label.PackName" :
            IntegrationArchive.Numbers(PackVersion.Text?.Trim()) is not { Length: 4 } ? "Integration.Version" :
            RequireLicence.IsChecked == true && string.IsNullOrWhiteSpace(Licence.Text) ? "Integration.LicenceRequired" : null;
        ErrorText.IsVisible = error != null;
        ErrorText.Text = error == null ? "" : I18nManager.Instance[error];
        var confirm = this.FindAncestorOfType<HostDialog>()?.FindControl<Button>("CloseBtn");
        if (confirm != null) confirm.IsEnabled = error == null;
        return error == null;
    }

    private async void PickIcon_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = I18nManager.Instance["Integration.Icon"], AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
            });
            if (files.Count > 0) IconFile.Text = files[0].TryGetLocalPath();
        }
        catch (Exception ex) { ErrorText.IsVisible = true; ErrorText.Text = ex.Message; }
    }

    internal IntegrationExport CreateRequest(VersionConfig instance)
    {
        if (!Validate()) throw new InvalidDataException(ErrorText.Text);
        var info = new PackInfo
        {
            Name = PackName.Text!.Trim(), Version = IntegrationArchive.Numbers(PackVersion.Text!.Trim())!,
            Description = PackDescription.Text?.Trim() ?? "", MostAllowLicence = RequireLicence.IsChecked == true,
            VersionInfo = IntegrationPackager.Describe(instance.Info),
            Authors = [new PackAuthor
            {
                Name = string.IsNullOrWhiteSpace(PackAuthorName.Text) ? "Creator" : PackAuthorName.Text.Trim(),
                Links = (PackAuthorLink.Text ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList()
            }]
        };
        var include = new PackEnableConfig
        {
            IsEnableArchive = EnableArchive.IsChecked == true, IsEnableBehaviorPack = EnableBehaviorPack.IsChecked == true,
            IsEnableDllFile = EnableDllMods.IsChecked == true, IsEnableResourcePack = EnableResourcePack.IsChecked == true,
            IsEnableSkinPack = EnableSkinPack.IsChecked == true, IsEnableCapes = EnableCapes.IsChecked == true,
            IsEnableLeviLamina = EnableLevi.IsChecked == true, IsEnableConfig = EnableConfig.IsChecked == true
        };
        return new(info, include, Readme.Text ?? "", Licence.Text ?? "", IconFile.Text?.Trim(), (SourceUser.SelectedItem as UserFolderItem)?.Folder);
    }
}
