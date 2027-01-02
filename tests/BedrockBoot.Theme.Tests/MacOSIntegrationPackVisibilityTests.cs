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
using Avalonia.Headless.XUnit;
using BedrockBoot.Models.Pack.Game.Integration;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;
using Xunit;
using CoreGlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Theme.Tests;

[Collection("Image loader UI")]
public sealed class MacOSIntegrationPackVisibilityTests
{
    [AvaloniaTheory]
    [InlineData("UWP")]
    [InlineData("GDK")]
    public void OnlyMacOSUwpPacksGetADismissOnlyUnsupportedDialog(string buildType)
    {
        // This is the guard used before the install UI and version/source lookup;
        // do not enter the supported install flow, which can access the network.
        var info = MainManager.CreateUnsupportedIntegrationPackDialog(Preview(buildType));
        if (!OperatingSystem.IsMacOS() || buildType != "UWP")
        {
            Assert.Null(info);
            return;
        }

        Assert.NotNull(info);
        Assert.Equal(I18nManager.Instance["MainWindow.Dialog.UnsupportedSys.Title"], info.Title);
        Assert.Equal(string.Format(I18nManager.Instance["Pack.Isolation.UnsupportedBuildType"], "UWP"),
            Assert.IsType<TextBlock>(info.Content).Text);
        Assert.Equal(I18nManager.Instance["Shared.Action.Close"], info.CloseButtonText);
        Assert.Null(info.PrimaryButtonText);
        Assert.Null(info.SecondaryButtonText);
        Assert.Null(info.CloseAction);
        Assert.Null(info.PrimaryAction);
        Assert.Null(info.SecondaryAction);

        var dialog = new DialogContent(info);
        Assert.True(dialog.FindControl<Button>("CloseBtn")!.IsVisible);
        Assert.False(dialog.FindControl<Button>("PrimaryBtn")!.IsVisible);
        Assert.False(dialog.FindControl<Button>("SecondaryBtn")!.IsVisible);
    }

    [AvaloniaFact]
    public void UnsupportedUwpPackDoesNotHideGeneralOrIntegrationPackImport()
    {
        var root = Directory.CreateTempSubdirectory("bb-integration-visibility-");
        var previous = CoreGlobalModel.Config;
        try
        {
            CoreGlobalModel.Config = new ConfigEntity<ConfigEntry>(Path.Combine(root.FullName, "config.json"), false);
            CoreGlobalModel.Config.Data.GameFolders = [];
            // Use the scan-free page constructor; no real game directories are read.
            var page = new MainManager([]);
            _ = MainManager.CreateUnsupportedIntegrationPackDialog(Preview("UWP"));
            Assert.Null(MainManager.CreateUnsupportedIntegrationPackDialog(Preview("GDK")));
            foreach (var name in new[] { "ImportGameBtn", "ImportIntegrationPackBtn" })
            {
                var button = page.FindControl<Button>(name)!;
                Assert.True(button.IsVisible);
                Assert.True(button.IsEnabled);
            }
        }
        finally
        {
            CoreGlobalModel.Config = previous;
            root.Delete(true);
        }
    }

    private static IntegrationPreview Preview(string buildType) => new(new PackInfo
    {
        Name = "Test pack", Version = [1, 0, 0, 0],
        VersionInfo = new() { BuildType = buildType, Version = [1, 26, 60, 2], VersionStr = "1.26.60.02" }
    }, "", "", null, false, false, "", new());
}
