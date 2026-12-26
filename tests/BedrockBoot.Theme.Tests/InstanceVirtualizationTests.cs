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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using Xunit;

namespace BedrockBoot.Theme.Tests;

[Collection("Image loader UI")]
public sealed class InstanceVirtualizationTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void ManagerBuildsOnlyViewportCardsAndRetainsSelectionAndIconsWhenScrolling()
    {
        var games = Enumerable.Range(0, 1000).Select(i => new VersionConfig
        {
            Info = new()
            {
                VersionName = $"Instance {i}", Version = "1.26.10",
                VersionType = i % 2 == 0 ? MinecraftGameTypeVersion.Release : MinecraftGameTypeVersion.Preview
            },
            Config = new() { IsEditModel = i % 2 == 0 }
        }).ToList();

        // InitializeComponent sets Content even for a card that never enters the visual tree.
        var constructed = new HashSet<GameItem>();
        using var subscription = ContentControl.ContentProperty.Changed.AddClassHandler<GameItem>(
            (item, _) => constructed.Add(item));
        var page = new MainManager(games);
        var list = page.FindControl<ListBox>("GameScro")!;
        Assert.Same(games, list.ItemsSource);
        Assert.Empty(constructed);

        var window = new Window { Content = page, Width = 960, Height = 600 };
        try
        {
            window.Show();
            Layout();
            var realized = list.GetRealizedContainers().Count();
            output.WriteLine($"First viewport: constructed {constructed.Count} GameItems, realized {realized} of {games.Count} instances.");
            Assert.InRange(constructed.Count, 1, 50);
            Assert.InRange(realized, 1, constructed.Count);
            CheckCard(0);

            list.SelectedIndex = 0;
            Layout();
            list.ScrollIntoView(games.Count - 1);
            Layout();
            CheckCard(games.Count - 1);
            list.ScrollIntoView(0);
            Layout();
            CheckCard(0);
            Assert.Same(games[0], list.SelectedItem);
            Assert.True(constructed.Count < games.Count);
        }
        finally { window.Close(); }

        void Layout()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        void CheckCard(int index)
        {
            var container = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(index));
            var item = Assert.Single(container.GetVisualDescendants().OfType<GameItem>());
            Assert.Contains(item, constructed);
            Assert.Same(games[index], item.VersionInfo);
            Assert.Equal(games[index].Info.VersionName, item.FindControl<TextBlock>("VersionName")!.Text);
            Assert.Equal(games[index].Config.IsEditModel, item.FindControl<LabelBox>("EditModule")!.IsVisible);
            Assert.NotNull(item.FindControl<SettingCard>("Card")!.ImageIcon);
        }
    }
}
