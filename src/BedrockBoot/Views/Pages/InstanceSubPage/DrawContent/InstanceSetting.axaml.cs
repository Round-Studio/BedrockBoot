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

    public void UpdateUi()
    {
        IsEdit = false;

#if LINUX || OSX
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
        RenderApi.IsVisible = IsRunAdminCard.IsVisible = VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.GDK &&
                                             !GlobalModel.Config.Data.IsUseMultipleUsers;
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
        OverlayScaleCombo.SelectedIndex = GetOverlayScaleIndex(VersionInfo.Config.UiOverlayScale);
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

    private static readonly float[] OverlayScalePresets = [0f, 0.75f, 1.0f, 1.25f, 1.5f, 1.75f, 2.0f];

    private static int GetOverlayScaleIndex(float scale)
    {
        if (scale <= 0f) return 0; // 自动
        var best = 2; // 100%
        var bestDiff = float.MaxValue;
        for (var i = 1; i < OverlayScalePresets.Length; i++)
        {
            var diff = System.Math.Abs(OverlayScalePresets[i] - scale);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = i;
            }
        }
        return best;
    }

    private void OverlayScaleCombo_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsEdit) return;
        var idx = OverlayScaleCombo.SelectedIndex;
        if (idx < 0 || idx >= OverlayScalePresets.Length) return;
        VersionInfo.Config.UiOverlayScale = OverlayScalePresets[idx];
        GameInfoHelper.SaveVersionConfig(VersionInfo);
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