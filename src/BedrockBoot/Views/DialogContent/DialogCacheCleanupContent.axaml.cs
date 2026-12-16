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
using Avalonia.Interactivity;
using BedrockBoot.Localization;
using BedrockBoot.Views.Control.Items;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Helper;
using Kind = BedrockBoot.Standard.Enum.Config.CacheCleanupCategories;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogCacheCleanupContent : UserControl
{
    private const string Key = "Settings.Universal.Cache.";
    private readonly CleanupChoice[] _choices = [];
    private readonly Action<IReadOnlySet<Kind>>? _confirm;

    public DialogCacheCleanupContent() => InitializeComponent();

    internal DialogCacheCleanupContent(StorageBreakdown breakdown, Kind initial, Action<IReadOnlySet<Kind>> confirm) : this()
    {
        _confirm = confirm;
        _choices = breakdown.Slices.Select(slice =>
            new CleanupChoice(slice, slice.Category == initial, UpdateEstimate)).ToArray();
        Selections.ItemsSource = _choices;
        UpdateEstimate();
    }

    private void UpdateEstimate()
    {
        var selected = _choices.Where(item => item.Selected).Select(item => item.Slice).ToArray();
        var count = selected.Sum(item => item.FileCount);
        Estimate.Text = selected.Length == 0 ? Localizer.Get(Key + "SelectCategory")
            : Localizer.Get(Key + "Estimate", count, SizeHelper.FormatBytes(selected.Sum(item => item.Bytes)));
        VersionsWarning.IsVisible = selected.Any(item => item.Category == Kind.Versions);
        PackageWarning.IsVisible = selected.Any(item => item.Category == Kind.GamePackages);
        ConfirmButton.IsEnabled = count > 0;
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => _ = DialogHost.Close();

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!ConfirmButton.IsEnabled || _confirm == null) return;
        ConfirmButton.IsEnabled = false;
        var selected = _choices.Where(item => item.Selected && item.Slice.FileCount > 0)
            .Select(item => item.Slice.Category).ToHashSet();
        _ = DialogHost.Close();
        if (selected.Count > 0) _confirm(selected);
    }
}

internal sealed class CleanupChoice(StorageSlice slice, bool selected, Action changed)
{
    public StorageSlice Slice { get; } = slice;
    public string Amount => Localizer.Get("Settings.Universal.Cache.Amount", Slice.FileCount, Slice.Size);

    public bool Selected
    {
        get => selected;
        set
        {
            if (selected == value) return;
            selected = value;
            changed();
        }
    }
}
