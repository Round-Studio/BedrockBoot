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
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Core.Global;
using BedrockBoot.Models;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.Pages.SettingSubPage;

public partial class SettingUniversal : ISettingPage
{
    public SettingUniversal()
    {
        InitializeComponent();

        // 面包屑导航国际化
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                // 使用国际化 Key，当语言切换时，Breadcrumb 通常需要重新加载或使用绑定
                ItemName = "Setting.Universal.Breadcrumb.Root"
            }
        };

        // 初始化 UI 状态
        TaskBarJumpItem.IsChecked = GlobalModel.Config.Data.IsTaskBarJumpItem;
        GatInfo.IsChecked = GlobalModel.Config.Data.GatherInfo;
        // LanguageChoose.SelectedIndex = (int)GlobalModel.Config.Data.Language;
        LaunchBehaviorChoose.SelectedIndex = (int)GlobalModel.Config.Data.LaunchBehavior;
        RestoreWhenAllGamesExitedToggle.IsChecked = GlobalModel.Config.Data.RestoreWhenAllGamesExited;
        UpdateRestoreOptionVisibility();
        UseHardwareDecode.IsChecked = GlobalModel.Config.Data.IsUseHardwareDecode;
        CheckDeveloperModeAtStartup.IsChecked = GlobalModel.Config.Data.IsCheckDeveloperModeAtStartup;
#if WINDOWS
        CheckAppSdkAtStartup.IsChecked = GlobalModel.Config.Data.IsCheckAppSdkAtStartup;
#else
        AppSdkCheckCard.IsVisible = false;
#endif
        UseBetaUI.IsChecked = GlobalModel.Config.Data.IsUseBeta;
        AnnouncementBox.SelectedIndex = GlobalModel.Config.Data.AnnouncementLevel.Rank();

#if LINUX
        JumpListCard.IsVisible = false;
        DeveloperModeCheckCard.IsVisible = false;
        UrlProtocolCard.IsVisible = false;
        HelpInfo.IsVisible = false;
#endif

        IsEdit = true;
    }

    private void CacheSettings_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new CacheSettings());
    }

    private void AnnouncementBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsEdit || AnnouncementBox.SelectedIndex < 0) return;
        GlobalModel.Config.Data.AnnouncementLevel = AnnouncementLevels.Ordered[AnnouncementBox.SelectedIndex];
        GlobalModel.Config.Save();
        _ = Models.Announcements.AnnouncementDialogs.ShowPendingAsync();
    }

    private void SoftwareUpdate_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new UniversalSoftwareUpdate());
    }

    private void DebugBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new UniversalDebug());
    }

    private void TaskBarJumpItem_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsTaskBarJumpItem = TaskBarJumpItem.IsChecked ?? false;
            GlobalModel.Config.Save();

            PlatformCore.JumpList!.ConfigureJumpList();
        }
    }

    /*private void LanguageChoose_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            // 更新配置中的语言枚举
            var selectedLanguage = (LanguageEnum)LanguageChoose.SelectedIndex;
            GlobalModel.Config.Data.Language = selectedLanguage;
            GlobalModel.Config.Save();

            // 执行语言切换核心逻辑
            I18nManager.Instance.SystemLanguage(selectedLanguage);

            // 面包屑无需手动刷新：条目里存的是本地化键，
            // MainSettingPage 会在切语言后统一重新解析（见 MainSettingPage.RefreshBreadcrumb）。
        }
    }*/

    private void GatInfo_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.GatherInfo = (bool)GatInfo.IsChecked!;
            GlobalModel.Config.Save();
        }
    }

    private void LaunchBehaviorChoose_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.LaunchBehavior = (LaunchBehaviorEnum)LaunchBehaviorChoose.SelectedIndex;
            GlobalModel.Config.Save();
            UpdateRestoreOptionVisibility();
        }
    }

    private void RestoreWhenAllGamesExitedToggle_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.RestoreWhenAllGamesExited = RestoreWhenAllGamesExitedToggle.IsChecked ?? true;
            GlobalModel.Config.Save();
        }
    }

    private void UpdateRestoreOptionVisibility()
    {
        var behavior = (LaunchBehaviorEnum)LaunchBehaviorChoose.SelectedIndex;
        RestoreWhenAllGamesExitedCard.IsVisible = behavior is
            LaunchBehaviorEnum.MinimizeAndRestore or
            LaunchBehaviorEnum.HideAndRestore;
    }

    private void UseHardwareDecode_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsUseHardwareDecode = (bool)UseHardwareDecode.IsChecked!;
            GlobalModel.Config.Save();
            PlatformCore.CoreInit?.UpdateUseHardwareDecode(GlobalModel.Config.Data.IsUseHardwareDecode);
        }
    }

    private void CheckDeveloperModeAtStartup_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsCheckDeveloperModeAtStartup = CheckDeveloperModeAtStartup.IsChecked ?? false;
            GlobalModel.Config.Save();
        }
    }

    private void CheckAppSdkAtStartup_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!IsEdit) return;
        GlobalModel.Config.Data.IsCheckAppSdkAtStartup = CheckAppSdkAtStartup.IsChecked ?? false;
        GlobalModel.Config.Save();
    }

    private void UseBetaUI_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsUseBeta = (bool)UseBetaUI.IsChecked!;
            GlobalModel.Config.Save();
            
            Models.Global.GlobalModel.MainWindow.SetReboot();
        }
    }

    private void Language_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new UniversalLanguage());
    }

    private void UrlProtocolCard_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new UniversalUrlScheme());
    }
}
