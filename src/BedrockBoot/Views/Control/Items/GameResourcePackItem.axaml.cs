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
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DialogContent.Skin;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Control.Items;

public partial class GameResourcePackItem : UserControl
{
	private readonly ImageLoader _imageLoader = ImageLoader.Shared;
    public GameResourcePackItem()
    {
        InitializeComponent();
    }

    public GameResourcePackItem(ResourcePackManifest maf, bool isImport = false) : this()
    {
        ResourcePackManifest = maf;
        UpdateUI();
        ControlBox.IsVisible = !isImport;
        Loaded += (sender, args) => 
            SettingBtn.IsVisible = IsEnableEdit;
    }

    private static I18nManager i18n => I18nManager.Instance;
    public Action? RefreshCallBack { get; set; }
    public ResourcePackManifest ResourcePackManifest { get; set; } = null!;
    public bool IsEnableEdit { get; set; } = false;

    public async Task UpdateUI()
    {
        if (ResourcePackManifest == null) return;

        try
        {
            if (ResourcePackManifest.PackIconBytes != null)
            {
                if (Card.ImageIcon is IDisposable disposable) disposable.Dispose();

                using var ms = new MemoryStream(ResourcePackManifest.PackIconBytes);
                // 图标只显示 32x32，按 64 宽解码，避免原图整张解码占内存
                Card.ImageIcon = Bitmap.DecodeToWidth(ms, 64);
            }
            else if (!string.IsNullOrEmpty(ResourcePackManifest.PackIcon))
            {
                if (Card.ImageIcon is IDisposable disposable) disposable.Dispose();

                Card.ImageIcon = await _imageLoader.LoadIconAsync(ResourcePackManifest.PackIcon, 64);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Failed to load pack icon: {ex.Message}");
        }

        ViewBtn.IsVisible = ResourcePackManifest.PackType == ResourcePackType.Skin;
        PackName.MinecraftText = ResourcePackManifest.Header.Name;
        PackDescription.MinecraftText = string.IsNullOrEmpty(ResourcePackManifest.Header.Description)
            ? I18nManager.Instance["UI.Item.Pack.NoDescription"]
            : ResourcePackManifest.Header.Description;
        if (!string.IsNullOrEmpty(ResourcePackManifest.Header.Version))
            PackVersion.Text = ResourcePackManifest.Header.Version;
        GameVersion.IsVisible = !string.IsNullOrEmpty(ResourcePackManifest.Header.Version);
        if (!string.IsNullOrEmpty(ResourcePackManifest.Header.MinEngineVersion))
            GameVersion.Text = $"Minecraft {ResourcePackManifest.Header.MinEngineVersion}";
        GameVersion.IsVisible = !string.IsNullOrEmpty(ResourcePackManifest.Header.MinEngineVersion);
    }

    private void DeleteBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Instance.Resource.Delete.Title"],
            Content = $"{i18n["Instance.Resource.Delete.Content"]}\n{i18n["Common.Action.Irreversible"]}",
            PrimaryButtonText = i18n["Shared.Action.Delete"],
            CloseButtonText = i18n["MainWindow.Common.Cancel"],
            AccountButton = DialogButtons.PrimaryButton,
            PrimaryAction = () =>
            {
                DialogHost.Show(new DialogInfo
                {
                    Title = i18n["Instance.Resource.Delete.Title"],
                    Content = i18n["Instance.Resource.Delete.Processing"]
                });

                Task.Run(async () =>
                {
                    var success = false;
                    try
                    {
                        if (Directory.Exists(ResourcePackManifest.PackRootPath))
                        {
                            Directory.Delete(ResourcePackManifest.PackRootPath, true);
                            success = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
                            {
                                Title = i18n["MainWindow.Dialog.Error.Title"],
                                Message = $"{i18n["Instance.Resource.Delete.Error"]}: {ex.Message}",
                                NoticeType = NoticeType.Error
                            });
                        });
                    }

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        DialogHost.Close();
                        if (success)
                        {
                            BedrockBoot.Views.DrawContent.DrawInstanceContent.RefreshStorage(this);
                            RefreshCallBack?.Invoke();
                        }
                    });
                });
            }
        });
    }

    private void ViewBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Pack.Preview.Skin"],
            Content = new DialogSkinPackViewerContent(ResourcePackManifest.PackRootPath),
            CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
        });
    }

    private void SettingBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogSettingResourcePackContent(ResourcePackManifest);
        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Pack.Edit.Behavior"],
            Content = dialog,
            CloseButtonText = I18nManager.Instance["Pack.Edit.Save"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            CloseAction = dialog.OnSave
        });
    }
}