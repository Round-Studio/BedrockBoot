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

using BedrockBoot.Standard.Entity.Progress;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using BedrockBoot.Models.Style;
using OnePointUI.Avalonia.Style.Core;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using Avalonia.VisualTree;
using BedrockBoot.Views.DialogContent.Install;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Avalonia.Headless.XUnit;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.TaskItem;
using BedrockBoot.Views.Pages.SettingSubPage.SettingDownloadPages;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class GameDownloadSourceTests
{
    private static GameDownloadUrlInfo Source(string name) => new() { Host = name, Url = $"https://{name}/package" };

    [AvaloniaFact]
    public void SegmentBarMatchesThemedProgressHeight()
    {
        var bar = new DownloadBar();
        var reference = new ProgressBar();
        var window = new Window
        {
            Width = 360, Height = 100, Content = new StackPanel { Children = { reference, bar } }
        };
        try
        {
            bar.Update(60, 100, [new(0, 25, false), new(25, 10, false), new(70, 25, true)]);
            window.Show();
            window.UpdateLayout();
            var segments = bar.FindControl<DownloadSegmentBar>("Segments")!;
            Assert.True(segments.Bounds.Height > 0);
            Assert.Equal(reference.Bounds.Height, segments.Bounds.Height);
            Assert.Equal(reference.Bounds.Width, segments.Bounds.Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DownloadBarShowsTransferSpeedAndRestoresNormalState()
    {
        var bar = new DownloadBar();
        bar.Update(new DownloadProgress { TotalBytes = 100, DownloadedBytes = 20, Segments = [new(50, 20, true)] });
        var segment = bar.FindControl<DownloadSegmentBar>("Segments")!;
        var normal = bar.FindControl<ProgressBar>("StandardBar")!;
        var speed = bar.FindControl<TextBlock>("Speed")!;
        Assert.True(segment.IsVisible);
        Assert.False(normal.IsVisible);
        Assert.True(speed.IsVisible);
        Assert.NotEmpty(speed.Text!);
        bar.Update(new DownloadProgress { TotalBytes = 100, DownloadedBytes = 10 });
        Assert.False(segment.IsVisible);
        Assert.True(normal.IsVisible);
        bar.Value = 100;
        Assert.False(speed.IsVisible);
    }

    [AvaloniaFact]
    public void SegmentBarUsesAbsoluteOffsetsAndHidesForSingleStream()
    {
        const long total = 8L << 30;
        var segment = new DownloadSegment(total / 2, total / 4, true);
        var bar = new DownloadSegmentBar();
        var progress = new DownloadProgressInfo(25, "", segment.Length, total) { Segments = [segment] };
        bar.Update(progress.TotalBytes, progress.Segments);
        Assert.True(bar.IsVisible);
        Assert.Equal(new Rect(200, 0, 100, 8), DownloadSegmentBar.GetBounds(segment, total, new Size(400, 8)));
        progress.Segments = null;
        bar.Update(progress.TotalBytes, progress.Segments);
        Assert.False(bar.IsVisible);
        bar.Update(0, null);
        Assert.False(bar.IsVisible);
    }

    [AvaloniaFact]
    public void DownloadErrorOffersSourceChangeOnTheRight()
    {
        var changes = 0;
        var info = TaskDownloadGameItem.CreateDownloadErrorDialog("Download", "Error", () => changes++);
        var dialog = new DialogContent(info);
        var window = new Window { Width = 800, Height = 400, Content = dialog };
        window.Show();
        try
        {
            window.UpdateLayout();
            var change = dialog.FindControl<Button>("CloseBtn")!;
            var confirm = dialog.FindControl<Button>("SecondaryBtn")!;
            Assert.Equal(I18nManager.Instance["Task.Game.Error.ChangeSource"], change.Content);
            Assert.Equal(I18nManager.Instance["MainWindow.Common.Confirm"], confirm.Content);
            Assert.Contains("AccentBorder", change.Classes);
            Assert.DoesNotContain("AccentBorder", confirm.Classes);
            Assert.True(confirm.Bounds.Right <= change.Bounds.Left);
            Assert.Null(info.SecondaryAction);
            info.CloseAction!();
            Assert.Equal(1, changes);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task InstallRequiresASelectedSourceOrLocalPackage()
    {
        var page = new DialogGameInstallInfoContent();
        var dialog = new DialogContent(new DialogInfo
        {
            Content = page, CloseButtonText = "Install", PrimaryButtonText = "Cancel"
        });
        var window = new Window { Content = dialog, Width = 800, Height = 600 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var install = dialog.FindControl<Button>("CloseBtn")!;
            var cancel = dialog.FindControl<Button>("PrimaryBtn")!;
            var cache = page.FindControl<CheckBox>("IsUsePackIns")!;
            var list = page.FindControl<ListBox>("SourceSelBox")!;
            Assert.False(install.IsEnabled);
            await page.LoadSourcesAsync(() => Task.FromResult<List<GameDownloadUrlInfo>>([]));
            Assert.False(install.IsEnabled);
            Assert.True(cancel.IsEnabled);

            cache.IsVisible = true;
            cache.IsChecked = true;
            Assert.True(install.IsEnabled);
            cache.IsChecked = false;
            Assert.False(install.IsEnabled);

            await page.PopulateSourcesAsync([Source("failed")], _ => Task.FromResult(false));
            Assert.False(install.IsEnabled);
            list.SelectedIndex = 0;
            Assert.True(install.IsEnabled);

            var pending = new TaskCompletionSource<List<GameDownloadUrlInfo>>();
            var loading = page.LoadSourcesAsync(() => pending.Task);
            Assert.False(install.IsEnabled);
            pending.SetResult([]);
            await loading;
            Assert.False(install.IsEnabled);
            await page.PopulateSourcesAsync([Source("good")], _ => Task.FromResult(true));
            Assert.True(install.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MissingSourcesStayInlineEvenAfterClosing()
    {
        var page = new DialogGameInstallInfoContent();
        var empty = page.FindControl<TextBlock>("NoSourcesText")!;
        var ring = page.FindControl<ProgressRing>("LoadRing")!;
        foreach (var fetch in new Func<Task<List<GameDownloadUrlInfo>>>[]
        {
            () => Task.FromResult<List<GameDownloadUrlInfo>>(null!),
            () => Task.FromResult<List<GameDownloadUrlInfo>>([]),
            () => Task.FromResult<List<GameDownloadUrlInfo>>([new() { Url = " " }]),
            () => throw new TimeoutException()
        })
        {
            await page.LoadSourcesAsync(fetch);
            Assert.True(empty.IsVisible);
            Assert.False(ring.IsVisible);
            Assert.False(page.SourcesReady);
            page.ExecuteInstallTask();
        }

        var completion = new TaskCompletionSource<List<GameDownloadUrlInfo>>();
        var pending = page.LoadSourcesAsync(() => completion.Task);
        Assert.True(ring.IsVisible);
        page.ExecuteInstallTask();
        completion.SetResult([]);
        await pending;
        Assert.False(ring.IsVisible);
        Assert.True(empty.IsVisible);

        await page.PopulateSourcesAsync([Source("failed")], _ => Task.FromResult(false));
        Assert.True(empty.IsVisible);
        var list = page.FindControl<ListBox>("SourceSelBox")!;
        Assert.Equal(-1, list.SelectedIndex);
        list.SelectedIndex = 0;
        Assert.True(page.SourcesReady);
    }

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
    public void InstallDialogUsesExtraHeightAndShowsUnavailableLoaderReason()
    {
        var page = new DialogGameInstallInfoContent();
        var border = new DialogBorder(new DialogInfo { Content = page, CloseButtonText = "Install" });
        var window = new Window { Content = border, Width = 1154, Height = 680 };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.Equal(new Thickness(50, 30), border.Margin);
            var loader = new BedrockBoot.Models.Pack.DllMods.Loaders.LeviLamina();
            var unavailable = new ModLoaderInstallItem(loader);
            page.ConfigureLeviLamina(unavailable, []);
            var missing = unavailable.FindControl<LabelBox>("UnavailableLabel")!;
            Assert.True(missing.IsVisible);
            Assert.False(unavailable.FindControl<LabelBox>("VersionLabel")!.IsVisible);
            var vanilla = new ModLoaderInstallItem(new BedrockBoot.Models.Pack.DllMods.Loaders.PreLoadNet());
            var tag = vanilla.FindControl<LabelBox>("VersionLabel")!;
            Assert.True(tag.IsVisible);
            Assert.Equal(I18nManager.Instance["Dialog.GameInstallInfo.VanillaLoaderOnly"], tag.Text);
            Assert.Equal(I18nManager.Instance["Dialog.GameInstallInfo.VanillaGame"],
                vanilla.FindControl<TextBlock>("LoaderName")!.Text);

            window.Content = new StackPanel { Children = { vanilla, unavailable } };
            var theme = ThemeManager.Instance;
            var previous = theme.CurrentTheme;
            try
            {
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                foreach (var adaptive in new[] { false, true })
                {
                    theme.SetTheme(variant);
                    AccentStyle.SetIsAdaptive(unavailable, adaptive);
                    window.UpdateLayout();
                    var fill = missing.GetVisualDescendants().OfType<Border>().First().Background;
                    var critical = (ISolidColorBrush)Application.Current!.Resources["SystemFillColorCriticalBrush"]!;
                    Assert.Equal(critical.Color, Assert.IsAssignableFrom<ISolidColorBrush>(fill).Color);
                    Assert.True(critical.Color.R > critical.Color.G && critical.Color.R > critical.Color.B);
                }
            }
            finally
            {
                theme.SetTheme(previous);
            }
            Assert.Equal(I18nManager.Instance["Dialog.GameInstallInfo.NoAvailableVersion"], missing.Text);
            Assert.Equal(loader.InstallDescription, unavailable.FindControl<TextBlock>("LoaderDesc")!.Text);

            var available = new ModLoaderInstallItem(loader);
            page.ConfigureLeviLamina(available, ["1.2.3", "1.2.2"]);
            var label = available.FindControl<LabelBox>("VersionLabel")!;
            Assert.True(label.IsVisible);
            Assert.Equal("1.2.3", label.Text);
            page.FindControl<ComboBox>("LeviLaminaVersionChooseBox")!.SelectedIndex = 1;
            Assert.Equal("1.2.2", label.Text);
            Assert.Equal(page.SelectedLeviLaminaVersion, label.Text);
            window.Content = available;
            window.UpdateLayout();
            available.Resources["AccentBackgroundBrush"] = Brushes.Teal;
            Assert.Equal(Brushes.Teal, label.Background);
            available.Resources["AccentBackgroundBrush"] = Brushes.Purple;
            Assert.Equal(Brushes.Purple, label.Background);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task InstallDialogKeepsFailedRowsReachableInAnIndependentScrollArea()
    {
        var page = new DialogGameInstallInfoContent();
        var dialog = new DialogContent(new DialogInfo { Content = page, CloseButtonText = "Install" });
        var window = new Window { Content = dialog, Width = 780, Height = 460 };
        window.Show();
        try
        {
            var sources = Enumerable.Range(0, 10).Select(i => Source($"server{i}")).ToList();
            page.Sources = sources;
            var list = page.FindControl<ListBox>("SourceSelBox")!;
            var result = new TaskCompletionSource<bool>();
            var pending = page.PopulateSourcesAsync(sources,
                item => item.GameDownloadUrlInfo == sources[0] ? result.Task : Task.FromResult(true));
            window.UpdateLayout();
            result.SetResult(false);
            await pending;
            window.UpdateLayout();

            Assert.Equal(10, list.ItemCount);
            Assert.Equal("1", page.FindControl<TextBlock>("FailedSourceCount")!.Text);
            Assert.Equal(1, page.SelectedSourceIndex);
            var name = page.FindControl<TextBox>("InstallName")!;
            var folder = page.FindControl<ComboBox>("InstallFolder")!;
            var namePos = name.TranslatePoint(default, window)!.Value;
            Assert.True(namePos.X > list.TranslatePoint(default, window)!.Value.X + list.Bounds.Width);
            Assert.True(namePos.Y < folder.TranslatePoint(default, window)!.Value.Y);

            var outer = page.FindAncestorOfType<ScrollViewer>()!;
            var inner = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(inner.ScrollBarMaximum.Y > 0);
            var bar = inner.GetVisualDescendants().OfType<ScrollBar>()
                .Single(b => b.Name == "PART_VerticalScrollBar");
            Assert.True(bar.IsEffectivelyVisible && bar.Bounds.Width > 0);
            var barLeft = bar.TranslatePoint(default, list)!.Value.X;
            foreach (var row in list.Items.OfType<ListBoxItem>())
            {
                var rowRight = row.TranslatePoint(new Point(row.Bounds.Width, 0), list)!.Value.X;
                Assert.True(rowRight < barLeft, $"Source row ends at {rowRight}, scrollbar starts at {barLeft}");
            }
            Assert.Equal(0, outer.ScrollBarMaximum.Y);
            var point = list.TranslatePoint(new Point(20, 40), window)!.Value;
            window.MouseWheel(point, new Vector(0, -1), RawInputModifiers.None);
            await Task.Delay(350);
            window.UpdateLayout();
            Assert.True(inner.Offset.Y > 0);
            inner.ScrollToEnd();
            window.UpdateLayout();
            window.MouseWheel(point, new Vector(0, -1), RawInputModifiers.None);
            await Task.Delay(350);
            window.UpdateLayout();
            Assert.Equal(0, outer.Offset.Y);
            Assert.Equal(namePos, name.TranslatePoint(default, window)!.Value);
            var last = Assert.IsType<ListBoxItem>(list.Items[9]);
            Assert.True(last.IsEffectivelyVisible && last.IsEnabled);
            var bottom = last.TranslatePoint(new Point(0, last.Bounds.Height), window)!.Value.Y;
            Assert.InRange(bottom, point.Y, window.Height - 60);
            list.SelectedItem = last;
            Assert.Equal(0, page.SelectedSourceIndex);
        }
        finally
        {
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
