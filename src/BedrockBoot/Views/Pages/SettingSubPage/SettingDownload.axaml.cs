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
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using BedrockBoot.Core.Models;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockBoot.Views.Pages.SettingSubPage.SettingDownloadPages;
using BedrockBoot.Views.Pages.SettingSubPage.SettingGamePages;
using BedrockBoot.Views.Pages.SettingSubPage.SettingUniversalPages;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Views.Pages.SettingSubPage;

public partial class SettingDownload : ISettingPage
{
    public SettingDownload()
    {
        InitializeComponent();

        // 面包屑导航国际化
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "Setting.Download.Breadcrumb.Root"
            }
        };

        // 加载最大连接数配置（自适应爬升的上限）
        ChunkCountSlider.Value = GlobalModel.Config.Data.DownloadChunkCount;

        // 旧版固定分片下载开关
        UseStaticChunk.IsChecked = GlobalModel.Config.Data.IsUseStaticChunkDownload;

        // 动态加载版本下载源（显示名走 i18n，源标识仅作身份）
        SourceBox.Items.Clear();
        foreach (var s in SourceList.VersionDataSources)
            SourceBox.Items.Add(new ComboBoxItem { Content = SourceList.GetSourceDisplayName(s.Key) });
        SourceBox.SelectedIndex = GlobalModel.Config.Data.VersionSourceIndex;

        // 动态加载 CurseForge 下载源
        CurseForgeSourceBox.Items.Clear();
        foreach (var s in SourceList.CurseForgeSource)
            CurseForgeSourceBox.Items.Add(new ComboBoxItem { Content = SourceList.GetSourceDisplayName(s.Key) });
        CurseForgeSourceBox.SelectedIndex = GlobalModel.Config.Data.CurseForgeSourceIndex;

        AutoTranslateCurseForge.IsChecked = GlobalModel.Config.Data.AutoTranslateCurseForgeSummaries;
        EnableFuzzySearch.IsChecked = GlobalModel.Config.Data.IsEnableFuzzySearch;

        GithubModeBox.SelectedIndex = (int)GlobalModel.Config.Data.GithubDownloadMode;
        UpdateProxyControls();
        if (LauncherHttp.HasInvalidConfiguration)
            ShowProxyError("Settings.Download.Proxy.InvalidActive");

        IsEdit = true;
    }

    private void GithubModeBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsEdit) return;
        var mode = (GithubDownloadMode)GithubModeBox.SelectedIndex;
        var config = GlobalModel.Config;
        var previous = config.Data.GithubDownloadMode;
        if (mode == previous || !System.Enum.IsDefined(mode)) return;

        config.Data.GithubDownloadMode = mode;
        try
        {
            config.Save();
            GithubSaveError.IsVisible = false;
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            config.Data.GithubDownloadMode = previous;
            GithubModeBox.SelectedIndex = (int)previous;
            GithubSaveError.IsVisible = true;
        }
    }

    private void UpdateProxyControls()
    {
        var mode = GlobalModel.Config.Data.HttpProxyMode;
        ProxyModeBox.SelectedIndex = System.Enum.IsDefined(mode) ? (int)mode : -1;
        EditProxyButton.IsVisible = mode == HttpProxyMode.Custom;
    }

    private void ProxyModeBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsEdit) return;
        var mode = (HttpProxyMode)ProxyModeBox.SelectedIndex;
        if (mode == GlobalModel.Config.Data.HttpProxyMode || !System.Enum.IsDefined(mode)) return;

        if (mode == HttpProxyMode.Custom)
        {
            // 确认地址后才切换模式，取消弹窗时保留原选项。
            UpdateProxyControls();
            ShowProxyDialog();
        }
        else if (!TrySaveProxySettings(mode, null))
        {
            UpdateProxyControls();
            ShowProxyError("Settings.Download.Proxy.SaveFailed");
        }
    }

    private void EditProxyButton_OnClick(object? sender, RoutedEventArgs e)
    {
        ShowProxyDialog();
    }

    private void ShowProxyDialog()
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Settings.Download.Proxy.Address"],
            Content = new DialogProxyAddressContent(GlobalModel.Config.Data.HttpProxyAddress,
                address => TrySaveProxySettings(HttpProxyMode.Custom, address))
        });
    }

    private bool TrySaveProxySettings(HttpProxyMode mode, string? address)
    {
        var config = GlobalModel.Config;
        var oldMode = config.Data.HttpProxyMode;
        var oldAddress = config.Data.HttpProxyAddress;
        if (oldMode == mode && oldAddress == address) return true;

        config.Data.HttpProxyMode = mode;
        config.Data.HttpProxyAddress = address;
        try
        {
            config.Save();
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            config.Data.HttpProxyMode = oldMode;
            config.Data.HttpProxyAddress = oldAddress;
            return false;
        }

        UpdateProxyControls();
        ProxyErrorText.IsVisible = false;
        Models.Global.GlobalModel.MainWindow.SetReboot();
        return true;
    }

    private void ShowProxyError(string key)
    {
        ProxyErrorText.Text = I18nManager.Instance[key];
        ProxyErrorText.IsVisible = true;
    }

    private void GameFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new GameFolders());
    }

    private void SoftwareUpdate_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new UniversalSoftwareUpdate());
    }

    private void NetworkTestBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new NetworkTest());
    }

    private void ChunkCountSlider_OnValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (IsEdit)
        {
            var newValue = (int)ChunkCountSlider.Value;
            if (newValue != GlobalModel.Config.Data.DownloadChunkCount)
            {
                GlobalModel.Config.Data.DownloadChunkCount = newValue;
                GlobalModel.Config.Save();
            }
        }
    }

    private void SourceBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.VersionSourceIndex = SourceBox.SelectedIndex;
            GlobalModel.Config.Save();
        }
    }

    private void CurseForgeSourceBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.CurseForgeSourceIndex = CurseForgeSourceBox.SelectedIndex;
            GlobalModel.Config.Save();
        }
    }

    private void AutoTranslateCurseForge_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!IsEdit) return;
        var config = GlobalModel.Config;
        var previous = config.Data.AutoTranslateCurseForgeSummaries;
        var enabled = AutoTranslateCurseForge.IsChecked == true;
        if (previous == enabled) return;

        config.Data.AutoTranslateCurseForgeSummaries = enabled;
        try
        {
            config.Save();
            TranslationSaveError.IsVisible = false;
        }
        catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
        {
            config.Data.AutoTranslateCurseForgeSummaries = previous;
            AutoTranslateCurseForge.IsChecked = previous;
            TranslationSaveError.IsVisible = true;
        }
    }

    private void UseStaticChunk_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsUseStaticChunkDownload = UseStaticChunk.IsChecked ?? false;
            GlobalModel.Config.Save();
        }
    }

    private void EnableFuzzySearch_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsEnableFuzzySearch = EnableFuzzySearch.IsChecked ?? false;
            GlobalModel.Config.Save();
        }
    }
}