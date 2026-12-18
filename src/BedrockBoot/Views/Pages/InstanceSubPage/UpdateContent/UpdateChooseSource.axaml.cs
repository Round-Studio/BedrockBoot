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
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.Control.Items;
using BedrockLauncher.Core;

namespace BedrockBoot.Views.Pages.InstanceSubPage.UpdateContent;

public partial class UpdateChooseSource : UserControl
{
    private readonly List<GameDownloadUrlInfo> _sources;

    public UpdateChooseSource()
    {
        InitializeComponent();
    }

    public UpdateChooseSource(BuildInfo buildInfo, List<GameDownloadUrlInfo> sources) : this()
    {
        _sources = sources;
        BuildInfo = buildInfo;
        UpdateUi();
    }

    public BuildInfo BuildInfo { get; }
    public string? SelectedUrl { get; private set; }

    private async void UpdateUi()
    {
        SourceSelBox.Items.Clear();
        LoadRing.IsVisible = true;

        var hasBestSourceSet = false;
        var itemList = new List<GameDownloadSourceItem>();

        for (var i = 0; i < _sources.Count; i++)
        {
            var urlInfo = _sources[i];
            var item = new GameDownloadSourceItem(urlInfo)
            {
                Margin = new(8)
            };
            var currentIndex = i;

            item.Pinged = index =>
            {
                if (!hasBestSourceSet)
                {
                    hasBestSourceSet = true;
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        LoadRing.IsVisible = false;
                        SourceSelBox.SelectedIndex = index;
                        SelectedUrl = _sources[index].Url;
                    });
                }
            };

            itemList.Add(item);
            SourceSelBox.Items.Add(new ListBoxItem { Content = item });
        }

        SourceSelBox.SelectionChanged += (_, _) =>
        {
            if (SourceSelBox.SelectedIndex >= 0 && SourceSelBox.SelectedIndex < _sources.Count)
                SelectedUrl = _sources[SourceSelBox.SelectedIndex].Url;
        };

        for (var i = 0; i < itemList.Count; i++)
            itemList[i].OnPing(i);
    }
}
