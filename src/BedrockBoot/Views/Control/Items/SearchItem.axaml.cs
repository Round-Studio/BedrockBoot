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
using System.Net.Http;
using BedrockBoot.Models.Pack.DllMods;
using BedrockBoot.Standard.Enum.Search;
using System.Threading.Tasks;
using BedrockBoot.Views.Helper;
using BedrockBoot.Core.Models;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Models.Helper;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;

namespace BedrockBoot.Views.Control.Items;

public partial class SearchItem : UserControl
{
    private static readonly HttpClient _httpClient = new(LauncherHttp.CreateHandler());
    private ImageLoader _imageLoader = new ImageLoader();
    public SearchItem()
    {
        InitializeComponent();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
	    base.OnUnloaded(e);
	    _imageLoader.Dispose();
    }

    public SearchItem(SearchResultItemInfo info) : this()
    {
        SearchResultItemInfo = info;
        ItemName.Text = info.Name;
        _ = SummaryComparison.ShowAsync(Description, info.Description, info.SummaryTranslation);
        Authors.Text = string.Join(", ", info.Authors);

        if (info.Labels.Count > 0) LabelsPanel.IsVisible = true;
        if (info.VersionTypeLabels.Count > 0 || info.HeaderLabels.Count > 0) HeaderLabelsPanel.IsVisible = true;

        info.Labels.ForEach(s => LabelsPanel.Children.Add(new LabelBox { Text = s }));
        foreach (var label in info.VersionTypeLabels)
            HeaderLabelsPanel.Children.Add(new LabelBox { Text = label, Classes = { "VersionMetadata" } });
        info.HeaderLabels.ForEach(s => HeaderLabelsPanel.Children.Add(new LabelBox { Text = s }));

        if (info.ResourceType == SearchResourceType.Minecraft && info.VersionTypeLabels.Count > 0 &&
            !string.IsNullOrEmpty(info.Id))
            _ = AddLoaderLabelsAsync(info.Id);

        Update();
    }

    public SearchResultItemInfo SearchResultItemInfo { get; set; }

    private async Task AddLoaderLabelsAsync(string gameVersion)
    {
        foreach (var entry in LoadersManager.AllLoaders)
        {
            try
            {
                if (await entry.AbleToInstallAsync(gameVersion))
                    HeaderLabelsPanel.Children.Add(new LabelBox { Text = entry.Create().LoaderName });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Loader compatibility check failed ({entry.Key}, {gameVersion}): {ex.Message}");
            }
        }
    }

    private async Task Update()
    {
        // 列表图标只显示 32x32，按 64 宽解码即可（兼容 2x 缩放），避免按原图全尺寸解码导致内存暴涨
        var icon = await _imageLoader.LoadImageBrushAsync(SearchResultItemInfo.IconUri, true, 64);
        if (icon != null)
        {
            Card.IsFontIcon = false;
            Card.ImageIcon = icon;
        }
    }


    private void Card_OnClick(object? sender, RoutedEventArgs e)
    {
        SearchResultItemInfo.OnClick?.Invoke(SearchResultItemInfo.JsonData);
    }
}