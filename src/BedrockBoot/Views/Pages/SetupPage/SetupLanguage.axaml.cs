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

using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace BedrockBoot.Views.Pages.SetupPage;

/// <summary>
///     初次使用向导第一页：选择显示语言。第一项是"跟随系统"，也是默认值；
///     选中即写入配置并立即切换语言，向导其余文案会跟着刷新。
/// </summary>
public partial class SetupLanguage : UserControl
{
    private bool _isEdit;

    public SetupLanguage()
    {
        InitializeComponent();

        ChooseLanguageBox.SelectedIndex = I18nManager.LanguageDict.Keys.ToList()
            .FindIndex(x => x == BedrockBoot.Core.Global.GlobalModel.Config.Data.Language);

        _isEdit = true;
    }

    private void ChooseLanguageBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isEdit || ChooseLanguageBox.SelectedIndex < 0)
            return;

        var key = I18nManager.LanguageDict.Keys.ToList()[ChooseLanguageBox.SelectedIndex];
        BedrockBoot.Core.Global.GlobalModel.Config.Data.Language = key;
        BedrockBoot.Core.Global.GlobalModel.Config.Save();

        I18nManager.Instance.SystemLanguage(key);
    }
}
