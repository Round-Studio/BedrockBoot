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

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Views.Pages.SettingSubPage;
using BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;
using BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using Round.SDK.Entity;
using Xunit;
using CoreGlobal = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Theme.Tests;

[Collection("Image loader UI")]
public sealed class MacOSFeatureVisibilityTests
{
    [AvaloniaFact]
    public void UnsupportedSettingsAreHiddenWithoutHidingSupportedFeaturesOrSaving()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var sandbox = new Sandbox();
        CoreGlobal.Config.Data.IsConsole = true;
        var original = JsonSerializer.Serialize(CoreGlobal.Config.Data);

        var accessibility = new SettingAccessibility();
        Assert.False(accessibility.FindControl<SettingCard>("MouseLockBtn")!.IsVisible);
        Assert.True(accessibility.FindControl<SettingCard>("SaveBackupBtn")!.IsVisible);
        Assert.True(accessibility.FindControl<ComboBox>("UIZoom")!.IsVisible);

        var debug = new UniversalDebug();
        Assert.False(debug.FindControl<SettingCard>("IsConsoleCard")!.IsVisible);
        Assert.False(debug.FindControl<TextBlock>("BaseGroupTitle")!.IsVisible);
        Assert.True(debug.FindControl<SettingCard>("ExceptionBtn")!.IsVisible);

        var universal = new SettingUniversal();
        Assert.Equal(ConfigEntry.SupportsHardwareDecode,
            universal.FindControl<SettingCard>("HardwareDecodeCard")!.IsVisible);
        Assert.False(universal.FindControl<SettingCard>("JumpListCard")!.IsVisible);
        Assert.False(universal.FindControl<SettingCard>("DeveloperModeCheckCard")!.IsVisible);
        Assert.False(universal.FindControl<SettingCard>("UrlProtocolCard")!.IsVisible);
        Assert.True(universal.FindControl<SettingCard>("Language")!.IsVisible);
        Assert.True(universal.FindControl<ComboBox>("LaunchBehaviorChoose")!.IsVisible);

        var game = new SettingGame();
        foreach (var name in new[] { "IsolationCard", "IsCheckUwpDependenceCard", "MouseLockBtn", "ProtonBtn", "IsUseNeoLaunchBox" })
            Assert.False(game.FindControl<SettingCard>(name)!.IsVisible);
        foreach (var name in new[] { "MacOSWineEnvBtn", "GameFolderBtn", "PublicSyncBtn", "SaveBackupBtn", "LaunchCommandBtn" })
            Assert.True(game.FindControl<SettingCard>(name)!.IsVisible);

        Assert.Equal(original, JsonSerializer.Serialize(CoreGlobal.Config.Data));
        Assert.Equal(0, sandbox.Saves);
        Assert.False(File.Exists(CoreGlobal.Config.Path));
    }

    [AvaloniaFact]
    public void UnsupportedBackgroundsFallBackOnlyInTheEditorAndKeepEnumIndices()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var sandbox = new Sandbox();
        foreach (var style in new[] { StyleType.Mica, StyleType.Blur, StyleType.LiveModel })
        {
            CoreGlobal.Config.Data.StyleConfig.StyleType = style;
            var original = JsonSerializer.Serialize(CoreGlobal.Config.Data);
            var page = new PersonalizationBackground();
            var selector = page.FindControl<ComboBox>("BackgroundTypeBox")!;

            Assert.Equal(Enum.GetValues<StyleType>().Length, selector.Items.Count);
            Assert.Equal((int)StyleType.Default, selector.SelectedIndex);
            foreach (var name in new[] { "MicaModel", "BlurModel", "LiveModel" })
                Assert.False(page.FindControl<ComboBoxItem>(name)!.IsVisible);
            foreach (var name in new[] { "BackgroundImageBox", "BackgroundMica" })
                Assert.False(page.FindControl<StackPanel>(name)!.IsVisible);
            foreach (var name in new[] { "LiveOptCard", "LiveBlurCard" })
                Assert.False(page.FindControl<SettingCard>(name)!.IsVisible);
            var expander = page.FindControl<SettingExpander>("BackgroundModeExpander")!;
            Assert.Contains("NoOptions", expander.Classes);
            Assert.False(expander.IsExpanded);
            Assert.Equal(original, JsonSerializer.Serialize(CoreGlobal.Config.Data));
        }
        Assert.Equal(0, sandbox.Saves);
        Assert.False(File.Exists(CoreGlobal.Config.Path));
    }

    [AvaloniaFact]
    public void SupportedBackgroundModesAndImageBlurRemainAvailable()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var sandbox = new Sandbox();
        foreach (var style in new[] { StyleType.Image, StyleType.AccentColor, StyleType.Voronoi, StyleType.Bubble, StyleType.Default })
        {
            CoreGlobal.Config.Data.StyleConfig.StyleType = style;
            var page = new PersonalizationBackground();
            var selector = page.FindControl<ComboBox>("BackgroundTypeBox")!;

            Assert.Equal((int)style, selector.SelectedIndex);
            Assert.True(Assert.IsType<ComboBoxItem>(selector.SelectedItem).IsVisible);
            Assert.Equal(style == StyleType.Image, page.FindControl<StackPanel>("BackgroundImageBox")!.IsVisible);
            Assert.True(page.FindControl<Slider>("BlurBar")!.IsVisible);
            Assert.False(page.FindControl<StackPanel>("BackgroundMica")!.IsVisible);
            Assert.False(page.FindControl<SettingCard>("LiveOptCard")!.IsVisible);
            Assert.False(page.FindControl<SettingCard>("LiveBlurCard")!.IsVisible);
            Assert.Equal(style, CoreGlobal.Config.Data.StyleConfig.StyleType);
        }
        Assert.Equal(0, sandbox.Saves);
        Assert.False(File.Exists(CoreGlobal.Config.Path));
    }

    private sealed class Sandbox : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("bb-macos-visibility-");
        private readonly ConfigEntity<ConfigEntry> _previous = CoreGlobal.Config;
        public int Saves { get; private set; }

        public Sandbox()
        {
            CoreGlobal.Config = new ConfigEntity<ConfigEntry>(Path.Combine(_root.FullName, "test.json"), false);
            CoreGlobal.Config.IsSave = true;
            CoreGlobal.Config.AfterSave += (_, _) => Saves++;
        }

        public void Dispose()
        {
            CoreGlobal.Config = _previous;
            _root.Delete(true);
        }
    }
}
