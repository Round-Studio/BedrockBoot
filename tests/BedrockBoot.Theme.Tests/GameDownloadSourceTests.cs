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
using Avalonia.Styling;
using BedrockBoot.Models.Style;
using OnePointUI.Avalonia.Style.Core;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using Avalonia.VisualTree;
using BedrockBoot.Views.Pages.SettingSubPage.SettingDownloadPages;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.Control.Items;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class GameDownloadSourceTests
{
    private static GameDownloadUrlInfo Source(string name) => new() { Host = name, Url = $"https://{name}/package" };

    [AvaloniaFact]
    public void SourceSeparatesReadSpeedFromResponseLatency()
    {
        var source = new GameDownloadSourceItem(Source("test"));
        var speed = source.FindControl<LabelBox>("PingBox")!;
        var latency = source.FindControl<LabelBox>("LatencyBox")!;
        Assert.False(latency.IsVisible);
        source.UpdateSpeedUI(1024 * 1024, TimeSpan.FromMilliseconds(125), TimeSpan.FromMilliseconds(750));
        Assert.Equal($"{8:F2} MB/s", speed.Text);
        Assert.Equal("750 ms", latency.Text);
        Assert.True(latency.IsVisible);
        Assert.Contains("Success", speed.Classes);
        Assert.Contains("Caution", latency.Classes);
    }

    [AvaloniaFact]
    public void NetworkLabelsFollowThemeBrushesWithOrWithoutAdaptiveColors()
    {
        var source = new GameDownloadSourceItem(Source("test"));
        var settings = new NetworkTest();
        var panel = new StackPanel { Children = { source, settings } };
        var window = new Window { Content = panel, Width = 760, Height = 600 };
        var theme = ThemeManager.Instance;
        var previous = theme.CurrentTheme;
        window.Show();
        try
        {
            window.UpdateLayout();
            var speed = source.FindControl<LabelBox>("PingBox")!;
            var latency = settings.GetVisualDescendants().OfType<LabelBox>()
                .First(label => label.Classes.Contains("NetworkStatus"));
            foreach (var (bytes, ms, success, status) in new[]
                     {
                         (6000000, 100, true, "Success"), (50000, 500, true, "Caution"),
                         (0, 1000, true, "Critical"), (100, 50, false, "Critical"),
                         (800000, 200, true, "Neutral")
                     })
            {
                speed.SetNetworkStatus(NetworkStatusStyle.ForSpeed(bytes));
                latency.SetNetworkStatus(NetworkStatusStyle.ForLatency(ms, success));
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                foreach (var adaptive in new[] { false, true })
                {
                    theme.SetTheme(variant);
                    AccentStyle.SetIsAdaptive(panel, adaptive);
                    window.UpdateLayout();
                    var expected = Application.Current!.Resources[$"SystemFillColor{status}Brush"];
                    foreach (var label in new[] { speed, latency })
                    {
                        var border = label.GetVisualDescendants().OfType<Border>().First();
                        Assert.Same(expected, border.Background);
                        Assert.Same(Application.Current.Resources["BackgroundBrush"], label.Foreground);
                    }
                }
            }
        }
        finally
        {
            theme.SetTheme(previous);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FailedSourcesAreLastAndNeverAutoSelected()
    {
        var list = new ListBox();
        var failed = Source("failed");
        var good = Source("good");
        await GameDownloadSourceItem.PopulateAsync(list, [failed, good], () => { },
            probe: item => Task.FromResult(item.GameDownloadUrlInfo == good));

        Assert.Equal(0, list.SelectedIndex);
        Assert.Same(good, GameDownloadSourceItem.GetSelectedSource(list));
        Assert.True(Assert.IsType<ListBoxItem>(list.Items[1]).IsEnabled);
        list.SelectedIndex = 1;
        Assert.Same(failed, GameDownloadSourceItem.GetSelectedSource(list));
    }

    [AvaloniaFact]
    public async Task AllFailuresLeaveSelectionEmptyUntilManualChoice()
    {
        var list = new ListBox();
        var first = Source("first");
        await GameDownloadSourceItem.PopulateAsync(list, [first, Source("second")], () => { },
            probe: _ => Task.FromResult(false));

        Assert.Equal(-1, list.SelectedIndex);
        list.SelectedIndex = 0;
        Assert.Same(first, GameDownloadSourceItem.GetSelectedSource(list));
    }

    [AvaloniaFact]
    public async Task LateResultsPreserveManualChoiceAcrossReordering()
    {
        var list = new ListBox();
        var failed = Source("failed");
        var slow = new TaskCompletionSource<bool>();
        var good = new TaskCompletionSource<bool>();
        var pending = GameDownloadSourceItem.PopulateAsync(list, [failed, Source("slow"), Source("good")],
            () => { }, probe: item => item.GameDownloadUrlInfo.Host switch
            {
                "failed" => Task.FromResult(false),
                "slow" => slow.Task,
                _ => good.Task
            });
        list.SelectedIndex = 2;
        slow.SetResult(false);
        good.SetResult(true);
        await pending;
        Assert.Equal(1, list.SelectedIndex);
        Assert.Same(failed, GameDownloadSourceItem.GetSelectedSource(list));
    }
}
