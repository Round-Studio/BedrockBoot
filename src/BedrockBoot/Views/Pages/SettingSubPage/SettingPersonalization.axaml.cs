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
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Core.Global;
using BedrockBoot.Models.Pack.Theme;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Items;

namespace BedrockBoot.Views.Pages.SettingSubPage;

public partial class SettingPersonalization : ISettingPage
{
    public SettingPersonalization()
    {
        InitializeComponent();

        // 面包屑导航国际化
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "Setting.Personalization.Breadcrumb.Root"
            }
        };
        UpdateUI();

        // IsRightLaunchButton (ListBox) calls BringIntoView on initial selection,
        // which scrolls the outer ScrollViewer down. Always reset to the top on entry.
        AttachedToVisualTree += (_, _) =>
            Dispatcher.UIThread.Post(() => MainScrollViewer.Offset = Vector.Zero, DispatcherPriority.Loaded);

#if RELEASE
        // 根据功能开关控制启用状态
        SetBackground.IsEnabled = BedrockBoot.Models.Global.GlobalModel.FunctionOption.IsEnableSettingBackground;
        SetColor.IsEnabled = BedrockBoot.Models.Global.GlobalModel.FunctionOption.IsEnableSettingColor;
        HomePanel.IsVisible = BedrockBoot.Models.Global.GlobalModel.FunctionOption.IsEnableSettingPersonalizationHome;
#endif
    }

    public void UpdateUI()
    {
        IsEdit = false;

        IsUseSystemWindow.IsChecked = GlobalModel.Config.Data.IsUseSystemWindow;
        IsRightLaunchButton.SelectedIndex = GlobalModel.Config.Data.IsRightLaunchButton ? 1 : 0;
        IsUseThemePack.IsChecked = GlobalModel.Config.Data.StyleConfig.IsUseThemePack;

        SetBackground.IsVisible = !GlobalModel.Config.Data.StyleConfig.IsUseThemePack;
        SetColor.IsVisible = !GlobalModel.Config.Data.StyleConfig.IsUseThemePack;
        SaveThemePack.IsVisible = !GlobalModel.Config.Data.StyleConfig.IsUseThemePack &&
                                  GlobalModel.Config.Data.StyleConfig.StyleType == StyleType.Image &&
                                  !string.IsNullOrEmpty(GlobalModel.Config.Data.StyleConfig.BackgroundImage);
        ThemePackManager.IsVisible = GlobalModel.Config.Data.StyleConfig.IsUseThemePack;

        IsUseBlurBackdrop.IsChecked = GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop;
        BackdropBlurRadius.Value = GlobalModel.Config.Data.StyleConfig.BlurBackdropRadius;

        IsEdit = true;
    }

    private void SetColor_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new PersonalizationColor());
    }

    private void SetBackground_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new PersonalizationBackground());
    }

    private void SetHome_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new PersonalizationHome());
    }

    private void IsUseSystemWindow_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.IsUseSystemWindow =
                (bool)IsUseSystemWindow.IsChecked!;
            GlobalModel.Config.Save();

            Models.Global.GlobalModel.MainWindow.UpdateWindowBorder();
        }
    }
    private void IsRightLaunchButton_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsEdit || IsRightLaunchButton.SelectedIndex is not (0 or 1))
            return;

        GlobalModel.Config.Data.IsRightLaunchButton = IsRightLaunchButton.SelectedIndex == 1;
        GlobalModel.Config.Save();
        MainPage.Instance?.UpdateLaunchLayout();
    }

    private void SetAudio_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new PersonalizationAudio());
    }

    private void IsUseThemePack_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.StyleConfig.IsUseThemePack = IsUseThemePack.IsChecked ?? false;
            GlobalModel.Config.Save();
            UpdateUI();
            Models.Global.GlobalModel.MainWindow.UpdateTheme();
        }
    }

    private void SaveThemePack_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogMakeThemePackContent();
        DialogHost.Show(new ()
        {
            Content = dialog,
            Title = I18nManager.Instance["Settings.Personalization.ExportTheme"],
            CloseButtonText = I18nManager.Instance["LevelSettings.Export.Action"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = async () =>
            {
                var manifest = dialog.Manifest;
                var maker = new ThemePackMaker(manifest);
                
                var storageProvider = TopLevel.GetTopLevel(this).StorageProvider;
                var options = new FilePickerSaveOptions
                {
                    Title = I18nManager.Instance["Settings.Personalization.SaveFile"],
                    DefaultExtension = ".rskin",
                    FileTypeChoices = new[]
                    {
                        new FilePickerFileType("*.rskin")
                    },
                    SuggestedFileName = "My Theme Pack.rskin"
                };

                var file = await storageProvider.SaveFilePickerAsync(options);
                Task.Run(async () =>
                {
                    await maker.StartMake(file?.Path.LocalPath!);
                    Avalonia.Threading.Dispatcher.UIThread.Invoke(() =>
                        Models.Global.GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo()
                        {
                            Title = I18nManager.Instance["LevelSettings.Export.Done"],
                            Message = string.Format(I18nManager.Instance["Settings.Personalization.ThemeExportedTo"], file?.Path.LocalPath)
                        }));
                });
            }
        });
    }

    private void ThemePackManager_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new PersonalizationThemePack());
    }

    private void SetFont_OnClick(object? sender, RoutedEventArgs e)
    {
        MainSettingPage.NavigateTo(new PersonalizationFont());
    }

    private void IsUseBlurBackdrop_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop = IsUseBlurBackdrop.IsChecked ?? false;
            GlobalModel.Config.Save();

            BlurBorder.SetGlobal(GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop, GlobalModel.Config.Data.StyleConfig.BlurBackdropRadius);
        }
    }

    private void BackdropBlurRadius_OnValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (IsEdit)
        {
            GlobalModel.Config.Data.StyleConfig.BlurBackdropRadius = (int)BackdropBlurRadius.Value;
            GlobalModel.Config.Save();

            BlurBorder.SetGlobal(GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop, GlobalModel.Config.Data.StyleConfig.BlurBackdropRadius);
        }
    }
}