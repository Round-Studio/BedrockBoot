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
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Mods;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Core.Models.Pack.Game.Mods;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Views.DialogContent;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Helper;

namespace BedrockBoot.Views.Control.Items;

public partial class GameModItem : ISetting
{
    private readonly IModsLoader _modsLoader;
    private readonly Models.Helper.ImageLoader _imageLoader = new();

    public GameModItem()
    {
        InitializeComponent();
    }

    public GameModItem(ModItemInfo info, IModsLoader modsLoader) : this()
    {
        ModInfo = info;
        _modsLoader = modsLoader;
        UpdateUI();
    }

    private static I18nManager i18n => I18nManager.Instance;

    public ModItemInfo ModInfo { get; private set; }
    public VersionConfig VersionConfig => _modsLoader.GameInstance;
    public Action? UpdateCallBack { get; set; }

    public void UpdateUI()
    {
        if (ModInfo == null) return;

        SettingModEnable.IsVisible = _modsLoader.ModsManager.IsModCanEnable;
        SettingModEnable.IsChecked = ModInfo.IsEnabled;

        if (_modsLoader.GetType() != typeof(PreLoadNet)) SettingBtn.IsVisible = false;
        FileName.Text = ModInfo.ModName;

        var fileSize = File.Exists(ModInfo.ModPath) ? new FileInfo(ModInfo.ModPath).Length : 0;
        var formattedSize = SizeHelper.FormatBytes(fileSize);

        VersionBox.IsVisible = !string.IsNullOrEmpty(ModInfo.Version);
        if (!string.IsNullOrEmpty(ModInfo.Version))
            VersionBox.Text = ModInfo.Version;

        var descs = new List<string>();

        if (ModInfo.ModInjectType == ModType.Inject)
            descs.Add($"{ModInfo.InjectDelay} ms");
        else
        {
            if (ModInfo.ModLoaderType == typeof(LeviLamina))
            {
                if (!string.IsNullOrEmpty(ModInfo.ModDescription))
                    descs.Add(ModInfo.ModDescription);
            }
        }

        descs.Add(formattedSize);
        Card.Description = string.Join(", ", descs);

        PreLoadBox.IsVisible =
            (ModInfo.ModInjectType == ModType.Native && ModInfo.ModLoaderType == typeof(PreLoadNet));

        LoadModIcon();

        IsEdit = true;
    }

    /// <summary>
    ///     来源图标（LeviLamina mod 安装/更新时拉到 .bb/icon.png）优先；
    ///     没有图标时回落默认字形。异步解码，失败静默保持字形。
    /// </summary>
    private async void LoadModIcon()
    {
        var iconUri = ModInfo?.IconUri;
        if (string.IsNullOrWhiteSpace(iconUri))
        {
            Card.IsFontIcon = true;
            return;
        }

        try
        {
            var bitmap = await _imageLoader.LoadIconAsync(iconUri, 64);
            if (bitmap == null)
            {
                Card.IsFontIcon = true;
                return;
            }

            Card.IsFontIcon = false;
            Card.ImageIcon = bitmap;
        }
        catch
        {
            Card.IsFontIcon = true;
        }
    }

    private void DeleteBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Instance.Mod.Delete.Title"],
            Content = $"{i18n["Instance.Mod.Delete.Content"]} {ModInfo.ModName}?\n{i18n["Common.Action.Irreversible"]}",
            PrimaryButtonText = i18n["Shared.Action.Delete"],
            CloseButtonText = i18n["MainWindow.Common.Cancel"],
            AccountButton = DialogButtons.PrimaryButton,
            PrimaryAction = () =>
            {
                try
                {
                    _modsLoader.ModsManager.Remove(ModInfo);
                    _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(VersionConfig.VersionPath);

                    UpdateCallBack?.Invoke();
                }
                catch (Exception ex)
                {
                    DialogHost.Show(new DialogInfo
                    {
                        Title = i18n["MainWindow.Dialog.Error.Title"],
                        Content = $"{i18n["Instance.Mod.Delete.Error"]} {ModInfo.ModName}:\n{ex.Message}",
                        CloseButtonText = i18n["MainWindow.Common.Confirm"]
                    });
                }
            }
        });
    }

    private void SettingBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogImportModContent
        {
            IsPreLoad = ModInfo.ModInjectType == ModType.Native,
            ModDelay = ModInfo.InjectDelay,
            ModFile = ModInfo.ModPath
        };

        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Instance.Mod.Setting.Title"],
            Content = dialog,
            CloseButtonText = i18n["MainWindow.Common.Save"],
            PrimaryButtonText = i18n["MainWindow.Common.Cancel"],
            CloseAction = () =>
            {
                if (string.IsNullOrEmpty(dialog.ModFile) || !File.Exists(dialog.ModFile))
                {
                    GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
                    {
                        Message = i18n["Instance.Mod.Import.InvalidPath"],
                        Title = i18n["MainWindow.Dialog.Error.Title"],
                        NoticeType = NoticeType.Error
                    });
                    return;
                }

                var modsDir = Path.Combine(VersionConfig.VersionPath, "config", "BedrockBoot2", "mods");
                if (!Directory.Exists(modsDir)) Directory.CreateDirectory(modsDir);

                var targetPath = Path.Combine(modsDir, Path.GetFileName(dialog.ModFile));

                try
                {
                    if (ModInfo.ModPath != targetPath)
                    {
                        if (File.Exists(ModInfo.ModPath)) File.Delete(ModInfo.ModPath);
                        File.Copy(dialog.ModFile, targetPath, true);
                        _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(VersionConfig.VersionPath);
                    }

                    var index = _modsLoader.ModsManager.GetAllMods().FindIndex(x => x.ModPath == ModInfo.ModPath);

                    if (index != -1)
                    {
                        ((PreLoaderModsManager)_modsLoader.ModsManager).ModsManager.ModsConfig.Data[index] = new ModInfo
                        {
                            File = targetPath,
                            InjectDelay = dialog.ModDelay,
                            IsPreLoad = dialog.IsPreLoad
                        };
                        ((PreLoaderModsManager)_modsLoader.ModsManager).ModsManager.ModsConfig.Save();

                        var newModInfo =
                            ((PreLoaderModsManager)_modsLoader.ModsManager).ModsManager.ModsConfig.Data[index];
                        ModInfo = new()
                        {
                            InjectDelay = newModInfo.InjectDelay,
                            ModInjectType = newModInfo.IsPreLoad ? ModType.Native : ModType.Inject,
                            ModPath = newModInfo.File,
                            ModName = Path.GetFileName(newModInfo.File),
                            ModLoaderType = typeof(PreLoadNet)
                        };
                        UpdateUI();
                        UpdateCallBack?.Invoke();
                    }
                }
                catch (Exception ex)
                {
                    GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
                    {
                        Message = ex.Message,
                        Title = i18n["MainWindow.Dialog.Error.Title"],
                        NoticeType = NoticeType.Error
                    });
                }
            }
        });
    }

    private void SettingModEnable_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (IsEdit)
        {
            IsEdit = false;
            ModInfo.IsEnabled = SettingModEnable.IsChecked ?? false;
            _modsLoader.ModsManager.SetEnable(ModInfo);
            IsEdit = true;
        }
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _imageLoader.Dispose();
    }
}