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
using System.Linq;
using Avalonia.Controls;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;

namespace BedrockBoot.Views.Control.Items.Instance.Mods;

/// <summary>
///     多匹配选择对话框里的单条模组项：本地模组名 + 候选数量，右侧 ComboBox 选来源（默认第一项）。
/// </summary>
public partial class LeviModMatchItem : UserControl
{
    private readonly ModUpdateInfo _info;
    private readonly LeviModEntry[] _candidates;

    public LeviModMatchItem()
    {
        InitializeComponent();
    }

    public LeviModMatchItem(ModUpdateInfo info) : this()
    {
        _info = info;
        _candidates = (info.Candidates ?? new()).ToArray();

        ModName.Text = info.LocalName;
        MatchDesc.Text = string.Format(
            I18nManager.Instance["Dialog.ModUpdate.ChooseMatch.CardDesc"],
            info.LocalVersion, _candidates.Length);

        SourceCombo.ItemsSource = _candidates.Select(FormatCandidate).ToList();
        SourceCombo.SelectedIndex = _candidates.Length > 0 ? 0 : -1;
    }

    /// <summary>用户当前选中的候选来源；未选时返回 null。</summary>
    public LeviModEntry? Selected => SourceCombo.SelectedIndex >= 0 && SourceCombo.SelectedIndex < _candidates.Length
        ? _candidates[SourceCombo.SelectedIndex]
        : null;

    private static string FormatCandidate(LeviModEntry entry)
    {
        var id = entry?.Id ?? "";
        // tooth 地址展示时去掉 github.com/ 前缀，太长的截断
        var shortId = id.StartsWith("github.com/") ? id.Substring("github.com/".Length) : id;
        if (shortId.Length > 32) shortId = shortId[..32] + "…";
        return string.IsNullOrEmpty(entry?.Name) ? shortId : $"{entry.Name} ({shortId})";
    }
}
