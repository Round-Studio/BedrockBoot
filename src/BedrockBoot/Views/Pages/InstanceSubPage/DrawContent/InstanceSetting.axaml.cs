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

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Helper;
using BedrockLauncher.Core;

namespace BedrockBoot.Views.Pages.InstanceSubPage.DrawContent;

public partial class InstanceSetting : UserControl
{
    public InstanceSetting()
    {
        InitializeComponent();
    }

    public InstanceSetting(VersionConfig versionInfo) : this()
    {
        VersionInfo = versionInfo;

        UpdateUi();
    }

    public VersionConfig VersionInfo { get; set; }
    public bool IsEdit { get; set; }
    private ComboBoxItem? _customUiOverlayScale;

    public void UpdateUi()
    {
        IsEdit = false;

#if LINUX
        IsolationCard.IsVisible = false;
        HighLevel.IsVisible = false;
        IsRunAdminCard.IsVisible = false;
        RenderApi.IsVisible = false;
#endif

#if RELEASE
        InstanceMod.IsVisible = BedrockBoot.Models.Global.GlobalModel.FunctionOption.IsEnableGameInstanceMods;
#endif

        InstanceIsolationPanel.IsVisible = InstanceIsolationPanel.IsEnabled =
            VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.GDK;
#if WINDOWS
        RenderApi.IsVisible = IsRunAdminCard.IsVisible = VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.GDK;
        VulkanInfo.IsVisible =
            VersionInfo.Config.VisualConfig.RenderBackend == Standard.Entity.Game.RenderBackend.Vulkan &&
            !Models.Pack.DllMods.PreLoadNet.RenderBackend.IsInstalled();
#endif
        InstanceArgs.Text = VersionInfo.Config.OtherCommand;
        InstanceConsole.IsChecked = VersionInfo.Config.IsConsole;
        InstanceEdit.IsChecked = VersionInfo.Config.IsEditModel;
        InstanceMod.IsChecked = VersionInfo.Config.IsModes;
        InstanceIsolated.IsChecked = VersionInfo.Config.IsVersionIsolated;
        InstanceDetailedLogs.IsChecked = VersionInfo.Config.IsDetailedLog;
        GameConfigSwitch.IsChecked = VersionInfo.Config.IsSyncPublicOptions;
        IsRunAdmin.IsChecked = VersionInfo.Config.SysWindowsConfig.IsUseAdminRun;
        HttpPatchEnable.IsChecked = VersionInfo.Config.IsEnableHttpPatch;
        PatchServerDiscoveryBlock.IsChecked = VersionInfo.Config.HttpPatchConfig.IsEnableServerDiscoveryBlock;
        PatchVisualBlur.IsChecked = VersionInfo.Config.VisualConfig.IsEnableMotionBlur;
        MotionValue.Value = VersionInfo.Config.VisualConfig.MotionBlurStrength;
        IsOpenGameLayering.IsChecked = VersionInfo.Config.IsEnableUiOverlay;
        UpdateUiOverlayScale();
        IsUseShortWatermark.IsChecked = VersionInfo.Config.IsShortWatermark;
        DataFolderComeType.SelectedIndex = (int)VersionInfo.Config.IsolatedConfig.IsolatedType;

        RenderBackend.SelectedIndex = (int)VersionInfo.Config.VisualConfig.RenderBackend;
        
        InstanceInsFolder.Items.Clear();

        InstanceInsFolder.Items.Add("独立于实例");
        InstanceInsFolder.Items.Add("进程根目录");
        InstanceInsFolder.Items.Add("游戏根目录");
        InstanceInsFolder.Items.Add("全局游戏目录");
        InstanceInsFolder.Items.Add("官方游戏目录");

        GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder.ForEach(folder =>
        {
            InstanceInsFolder.Items.Add(folder);
        });
        
        if ((int)VersionInfo.Config.IsolatedConfig.InstanceFolderConfig.PublicDataFolderType >= 5)
        {
            InstanceInsFolder.SelectedIndex =
                GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder.FindIndex(x =>
                    x == VersionInfo.Config.IsolatedConfig.InstanceFolderConfig.PublicSelectFolder) + 5;
        }
        else
        {
            InstanceInsFolder.SelectedIndex = (int)VersionInfo.Config.IsolatedConfig.InstanceFolderConfig.PublicDataFolderType;
        }

        IsEdit = true;
    }

    private void BoolTypeConfig_OnChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            VersionInfo.Config.IsConsole = (bool)InstanceConsole.IsChecked!;
            VersionInfo.Config.IsEditModel = (bool)InstanceEdit.IsChecked!;
            VersionInfo.Config.IsVersionIsolated = (bool)InstanceIsolated.IsChecked!;
            VersionInfo.Config.IsModes = (bool)InstanceMod.IsChecked!;
            VersionInfo.Config.IsDetailedLog = (bool)InstanceDetailedLogs.IsChecked!;
            VersionInfo.Config.IsSyncPublicOptions = (bool)GameConfigSwitch.IsChecked!;
            VersionInfo.Config.SysWindowsConfig.IsUseAdminRun = (bool)IsRunAdmin.IsChecked!;
            VersionInfo.Config.IsNativeException = true;
            VersionInfo.Config.IsEnableHttpPatch = (bool)HttpPatchEnable.IsChecked!;
            VersionInfo.Config.HttpPatchConfig.IsEnableServerDiscoveryBlock = (bool)PatchServerDiscoveryBlock.IsChecked!;
            VersionInfo.Config.VisualConfig.IsEnableMotionBlur = (bool)PatchVisualBlur.IsChecked!;
            VersionInfo.Config.IsEnableUiOverlay = (bool)IsOpenGameLayering.IsChecked!;
            VersionInfo.Config.IsShortWatermark = (bool)IsUseShortWatermark.IsChecked!;

            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }
    }

    private void TextTypeConfig_OnChanged(object? sender, TextChangedEventArgs e)
    {
        if (IsEdit)
        {
            VersionInfo.Config.OtherCommand = InstanceArgs.Text;
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }
    }

    private void MotionValue_OnValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (IsEdit)
        {
            VersionInfo.Config.VisualConfig.MotionBlurStrength = (int)MotionValue.Value;
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }
    }

    private void InstanceInsFolder_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            if (InstanceInsFolder.SelectedIndex >= 5)
            {
                VersionInfo.Config.IsolatedConfig.InstanceFolderConfig.PublicDataFolderType = GamePublicDataFolderType.Custom;
                VersionInfo.Config.IsolatedConfig.InstanceFolderConfig.PublicSelectFolder =
                    GlobalModel.Config.Data.PublicGameConfig.UserGameDataFolder[InstanceInsFolder.SelectedIndex - 5];
            }
            else
            {
                VersionInfo.Config.IsolatedConfig.InstanceFolderConfig.PublicDataFolderType = (GamePublicDataFolderType)InstanceInsFolder.SelectedIndex;
            }
            
            VersionInfo.Config.IsolatedConfig.IsolatedFolderString =
                IsolationCoreHelper.GetRealFolderFunc.Invoke(VersionInfo);
            
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }
    }

    private void DataFolderComeType_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            VersionInfo.Config.IsolatedConfig.IsolatedType = (ConfigType)DataFolderComeType.SelectedIndex;
            VersionInfo.Config.IsolatedConfig.IsolatedFolderString =
                IsolationCoreHelper.GetRealFolderFunc.Invoke(VersionInfo);
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }
    }

    private static bool TryGetUiOverlayScale(ComboBoxItem item, out float scale) =>
        float.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale);

    private void UpdateUiOverlayScale()
    {
        if (_customUiOverlayScale != null)
        {
            UiOverlayScale.Items.Remove(_customUiOverlayScale);
            _customUiOverlayScale = null;
        }
        var scale = VersionInfo.Config.UiOverlayScale;
        if (!float.IsFinite(scale) || scale <= 0f) scale = 0f;
        foreach (var value in UiOverlayScale.Items)
        {
            if (value is not ComboBoxItem item || !TryGetUiOverlayScale(item, out var preset) || preset != scale) continue;
            UiOverlayScale.SelectedItem = item;
            return;
        }
        _customUiOverlayScale = new ComboBoxItem
        {
            Content = $"{scale * 100f:0.##}%",
            Tag = scale.ToString("R", CultureInfo.InvariantCulture),
        };
        UiOverlayScale.Items.Add(_customUiOverlayScale);
        UiOverlayScale.SelectedItem = _customUiOverlayScale;
    }

    private void UiOverlayScale_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsEdit || !ReferenceEquals(e.Source, UiOverlayScale) ||
            UiOverlayScale.SelectedItem is not ComboBoxItem item || !TryGetUiOverlayScale(item, out var scale)) return;
        VersionInfo.Config.UiOverlayScale = scale;
        GameInfoHelper.SaveVersionConfig(VersionInfo);
    }

    private void RenderBackend_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            VersionInfo.Config.VisualConfig.RenderBackend = (RenderBackend)RenderBackend.SelectedIndex;
            GameInfoHelper.SaveVersionConfig(VersionInfo);
            
            UpdateUi();
        }
    }
}