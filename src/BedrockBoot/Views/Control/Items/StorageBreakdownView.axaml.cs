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
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Helper;
using Round.SDK.Helper;
using Kind = BedrockBoot.Standard.Enum.Config.CacheCleanupCategories;

namespace BedrockBoot.Views.Control.Items;

public partial class StorageBreakdownView : UserControl
{
    public StorageBreakdownView() => InitializeComponent();

    private void Category_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StorageSlice { CanOpen: true } slice } &&
            DataContext is StorageBreakdown row)
            row.Open?.Invoke(slice);
    }

    private void StorageSegments_OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Grid { DataContext: StorageBreakdown row } grid) return;
        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        foreach (var slice in row.Slices)
        {
            var segment = new Border { Background = slice.Color };
            Grid.SetColumn(segment, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition(slice.Bytes, GridUnitType.Star));
            grid.Children.Add(segment);
            if (slice.Category == Kind.None || slice.Bytes == 0) continue;
            ToolTip.SetTip(segment, slice.AccessibleName);
            segment.Cursor = new Cursor(StandardCursorType.Hand);
            segment.Tapped += (_, _) => row.Open?.Invoke(slice);
        }
    }

    // Update the existing columns and labels, keeping the same controls for the whole scan.
    internal void Advance(InstalledGameStorage.Overview target, double fraction)
    {
        if (DataContext is not StorageBreakdown row) return;
        ReadOnlySpan<long> bytes = [target.GameBytes, target.WorldBytes, target.BackupBytes, target.ResourceBytes,
            target.ModBytes, target.ShaderBytes, target.CapeBytes, target.ScreenshotBytes, target.SharedAssetBytes,
            target.UnusedAssetBytes];
        if (row.Slices.Count != bytes.Length) return;
        if (Segments.ColumnDefinitions.Count == bytes.Length)
            Segments.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        long displayed = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            var slice = row.Slices[i];
            var next = slice.Displayed + (long)Math.Ceiling((bytes[i] - slice.Displayed) * fraction);
            displayed += next;
            if (next == slice.Displayed) continue;
            slice.SetDisplayed(next);
            Segments.ColumnDefinitions[i].Width = new GridLength(next, GridUnitType.Star);
        }
        Segments.ColumnDefinitions[bytes.Length].Width =
            new GridLength(Math.Max(0, target.Bytes - displayed), GridUnitType.Star);
    }

    private void Categories_OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Avalonia.Controls.Primitives.UniformGrid grid)
            grid.Columns = e.NewSize.Width >= 480 ? 4 : 2;
    }
}

internal sealed class StorageBreakdown
{
    public Action<StorageSlice>? Open { get; init; }

    public StorageBreakdown(StorageScanCache.Launcher summary)
    {
        StorageSlice CacheSlice(Kind category, string label, string color)
        {
            var files = summary.Categories[category];
            return new(Localizer.Get("Settings.Universal.Cache." + label), files.Bytes,
                Brush.Parse(color), null, string.Empty, true, category, files.Count);
        }

        Slices =
        [
            CacheSlice(Kind.Images, "Images", "#6099E8"),
            CacheSlice(Kind.Versions, "Versions", "#40AD95"),
            CacheSlice(Kind.Translations, "Translations", "#A787DB"),
            CacheSlice(Kind.CurseForgeSearch, "CurseForgeSearch", "#D47754"),
            CacheSlice(Kind.GamePackages, "Packages", "#E0A04C")
        ];
    }

    public StorageBreakdown(InstalledGameStorage.Overview usage, string? path = null, bool arkeEnabled = false)
    {
        StorageSlice Slice(string label, long bytes, string color, string section) =>
            new(Localizer.Get("Settings.Universal.Cache." + label), bytes, Brush.Parse(color), path, section, section != "LeviLamina.Arke" || arkeEnabled);

        var slices = new List<StorageSlice>
        {
            Slice("SpaceGame", usage.GameBytes, "#6099E8", "Info"),
            Slice("SpaceWorld", usage.WorldBytes, "#40AD95", "Save"),
            Slice("SpaceBackup", usage.BackupBytes, "#E0A04C", "Backup"),
            Slice("SpaceResource", usage.ResourceBytes, "#A787DB", "Pack"),
            Slice("SpaceMods", usage.ModBytes, "#D37799", "Mods"),
            Slice("SpaceShaders", usage.ShaderBytes, "#7394B3", "LeviLamina.Arke"),
            Slice("SpaceCapes", usage.CapeBytes, "#BF885D", "Capes"),
            Slice("SpaceScreenshots", usage.ScreenshotBytes, "#89A64E", "Screenshots")
        };
        if (path == null)
        {
            slices.Add(Slice("SharedAssets", usage.SharedAssetBytes, "#4DACC5", string.Empty));
            slices.Add(Slice("UnusedAssets", usage.UnusedAssetBytes, "#DF7964", string.Empty));
        }
        Slices = slices;
    }

    public IReadOnlyList<StorageSlice> Slices { get; }
}

internal sealed record StorageSlice(string Title, long Bytes, IBrush Color, string? Path, string Section, bool CanOpen,
    Kind Category = Kind.None, int FileCount = 0) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public long Displayed { get; private set; } = Bytes;
    internal void SetDisplayed(long value)
    {
        Displayed = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Size)));
    }
    public string Size => SizeHelper.FormatBytes(Displayed);
    public bool IsLink => Path != null || Category != Kind.None;
    public string AccessibleName => $"{Title} · {Size}";
}
