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
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Plugin;
using BedrockBoot.Views.Pages.SettingSubPage.SettingPluginPages;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entry;

namespace BedrockBoot.Views.Control.Items;

public partial class PluginItem : UserControl
{
    private readonly PackConfig _info;
    private readonly bool _isInitializing = true;

    public PluginItem()
    {
        InitializeComponent();
    }

    public PluginItem(PackConfig info) : this()
    {
        _info = info;
        UpdateUI();

        // 设置初始开关状态
        EnableSwitch.IsChecked = _info.IsEnable;
        _isInitializing = false;

        // 绑定切换事件
        EnableSwitch.IsCheckedChanged += (s, e) =>
        {
            if (_isInitializing) return;

            var isChecked = EnableSwitch.IsChecked ?? false;

            // 执行文件重命名逻辑
            PluginLoader.TogglePlugin(_info, isChecked);
        };

        DeleteButton.Click += (s, e) =>
        {
            DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["Settings.Plugin.Manager.Delete"],
                Content = I18nManager.Instance["UI.Item.Plugin.DeleteConfirm"] + "\n" +
                          string.Format(I18nManager.Instance["Settings.Plugin.Manager.Delete.Plugin"], info.PackName),
                PrimaryButtonText = I18nManager.Instance["Shared.Action.Delete"],
                CloseButtonText = I18nManager.Instance["Shared.Action.Cancel"],
                AccountButton = DialogButtons.PrimaryButton,
                PrimaryAction = () =>
                {
                    if (PluginLoader.Delete(_info))
                    {
                        var manager = this.FindAncestorOfType<PluginManager>();
                        manager?.UpdateUI();
                    }
                }
            });
        };
    }

    public void UpdateUI()
    {
        NameBox.Text = _info.PackName;
        DescriptionBox.Text = _info.PackDescription;
        VersionBox.Text = _info.PackVersion;

        // 处理图标
        if (!string.IsNullOrEmpty(_info.PackIconPath) && File.Exists(_info.PackIconPath))
            _ = LoadIconAsync(_info.PackIconPath);
    }

    private async Task LoadIconAsync(string path)
    {
        try
        {
            var bitmap = await ImageLoader.Shared.LoadIconAsync(path, 64);
            if (bitmap == null) return;

            if (Card.ImageIcon is IDisposable previous) previous.Dispose();

            Card.ImageIcon = bitmap;
            Card.IsFontIcon = false;
        }
        catch
        {
            /* 忽略损坏的图片 */
        }
    }
}