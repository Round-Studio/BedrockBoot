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
using System.Linq;
using Avalonia.Controls;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;
using BedrockBoot.Views.Control.Items.Instance.Mods;

namespace BedrockBoot.Views.DialogContent.Loader.LeviLamina;

/// <summary>
///     更新确认框：每个可更新模组一条 LeviModUpdateItem（SettingCard + ToggleSwitch），默认全开。
///     滚动由 DialogHost 的 ScrollViewer 承担，这里不套。
/// </summary>
public partial class DialogConfirmLeviModUpdateContent : UserControl
{
    private readonly List<ModUpdateInfo> _items;
    private readonly Action<List<ModUpdateInfo>>? _onConfirmed;

    public DialogConfirmLeviModUpdateContent()
    {
        InitializeComponent();
    }

    public DialogConfirmLeviModUpdateContent(List<ModUpdateInfo> items, Action<List<ModUpdateInfo>>? onConfirmed) : this()
    {
        _items = items;
        _onConfirmed = onConfirmed;

        // 存在被兼容性过滤挡掉的模组时，说明文案提示原因（这些项不会出现在下面的列表里）
        var incompatible = items?.Count(x => x.IsRemoteIncompatible) ?? 0;
        DescText.Text = incompatible > 0
            ? string.Format(I18nManager.Instance["Dialog.ModUpdate.Confirm.DescWithIncompatible"], incompatible)
            : I18nManager.Instance["Dialog.ModUpdate.Confirm.Desc"];

        BuildList();
    }

    private void BuildList()
    {
        if (_items == null) return;

        UpdateList.Children.Clear();
        foreach (var info in _items)
            UpdateList.Children.Add(new LeviModUpdateItem(info));
    }

    /// <summary>对话框点"更新"后由 CloseAction 调用：把勾选的项交给确认回调。</summary>
    public void CommitSelections()
    {
        var selected = _items?.Where(x => x.IsSelectedForUpdate).ToList() ?? new List<ModUpdateInfo>();
        if (selected.Count == 0) return;

        _onConfirmed?.Invoke(selected);
    }
}
