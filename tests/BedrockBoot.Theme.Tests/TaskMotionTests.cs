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

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Transformation;
using BedrockBoot.Models;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.WatchDog.Entity;
using Avalonia.VisualTree;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Views.Helper;
using BedrockBoot.Views.TaskItem;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public sealed class TaskMotionTests(ITestOutputHelper output)
{
    private sealed class Job : UserControl, ITaskItem
    {
        public string Title => "Test job";
        public string StatusText => "";
        public bool IsCompleted { get; set; }
        public bool IsIndeterminate => false;
        public double Progress { get; private set; }
        public event Action<ITaskItem>? ProgressUpdated;

        public void Report(double value)
        {
            Progress = value;
            ProgressUpdated?.Invoke(this);
        }
    }

    [AvaloniaFact]
    public async Task OnlySuccessfulJobsLeaveATemporaryCheckWithoutRemountingTheirNeighbours()
    {
        var list = new StackPanel();
        var manager = new TaskManager();
        var badge = 0;
        using var panel = new TaskPanelItems(manager, list, () => true, () => { }, () => badge++);
        var window = new Window { Content = list, Width = 450, Height = 500 };
        try
        {
            window.Show();
            var first = new Job();
            var detached = 0;
            first.DetachedFromVisualTree += (_, _) => detached++;
            var firstId = manager.AddTask(first);
            var completed = new Job();
            var id = manager.AddTask(completed);
            var failed = new Job { IsCompleted = true };
            var failedId = manager.AddTask(failed);
            failed.Report(100);
            completed.Report(100);
            first.Report(25);
            Assert.Equal(75, manager.OverallProgress);
            manager.RemoveTask(failedId);
            manager.RemoveTask(failedId, true);
            Assert.Equal(2, list.Children.Count);
            Assert.All(list.Children, c => Assert.IsType<Job>(c));

            await Task.Run(() => manager.RemoveTask(id, true), TestContext.Current.CancellationToken);
            Assert.Same(first, Assert.Single(manager.Tasks).Item);
            Assert.Equal(25, manager.OverallProgress);
            Assert.Equal(0, detached);
            Assert.Equal(0, badge);
            var card = Assert.IsType<TaskSuccessCard>(list.Children[1]);
            Assert.Equal(completed.Title, card.FindControl<TextBlock>("TaskTitle")!.Text);
            var icon = card.FindControl<FontIcon>("CheckIcon")!;
            Assert.Equal("\uE73E", icon.Glyph);
            Assert.False(card.IsHitTestVisible);
            manager.RemoveTask(firstId, true);
            Assert.Empty(manager.Tasks);
            Assert.Equal(0, manager.OverallProgress);
            Assert.False(manager.HasRunningTasks);
            Assert.Equal(2, list.Children.OfType<TaskSuccessCard>().Count());

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            while (list.Children.Count > 0)
            {
                await Task.Delay(20, timeout.Token);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
            Assert.Equal(1, detached);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ProgressBurstsDoNotRebuildCardsAndClosedPanelOnlySignalsSuccessOnce()
    {
        var manager = new TaskManager();
        var list = new StackPanel();
        var badges = 0;
        var changes = 0;
        using var panel = new TaskPanelItems(manager, list, () => false, () => { }, () => badges++);
        list.Children.CollectionChanged += (_, _) => changes++;
        var job = new Job();
        var id = manager.AddTask(job);
        for (var i = 0; i < 10000; i++) job.Report(i % 101);
        Assert.Equal(1, changes);
        Assert.Same(job, Assert.Single(list.Children));
        manager.RemoveTask(id, true);
        manager.RemoveTask(id, true);
        manager.RemoveTask(manager.AddTask(new Job()));
        Assert.IsType<TaskSuccessCard>(Assert.Single(list.Children));
        Assert.Equal(4, changes);
        Assert.Equal(1, badges);
    }

    [AvaloniaFact]
    public async Task OpeningDrawerShowsEachRecentCompletionOnceBeforeRetiring()
    {
        var manager = new TaskManager();
        var list = new StackPanel();
        var open = false;
        using var panel = new TaskPanelItems(manager, list, () => open, () => { }, () => { });
        var window = new Window { Content = list, Width = 460, Height = 400 };
        try
        {
            window.Show();
            for (var i = 0; i < 3; i++) manager.RemoveTask(manager.AddTask(new Job()), true);
            manager.RemoveTask(manager.AddTask(new Job()));
            Assert.Empty(manager.Tasks);
            window.UpdateLayout();
            var checks = list.Children.Cast<TaskSuccessCard>().Select(card => card.FindControl<FontIcon>("CheckIcon")!).ToList();
            Assert.Equal(3, checks.Count);
            Assert.All(checks, icon => Assert.Equal(0, icon.Opacity));
            open = true;
            panel.OnOpened();
            panel.OnOpened();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (checks.Any(icon => icon.Opacity < 1))
            {
                await Task.Delay(16, timeout.Token);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
            Assert.Equal(3, list.Children.Count);
            while (list.Children.Count > 0)
            {
                await Task.Delay(16, timeout.Token);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CheckScalesAndSettlesEvenWhenRepeated()
    {
        var icon = new FontIcon { Glyph = "\uE73E" };
        var window = new Window { Content = icon };
        try
        {
            window.Show();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            UiMotion.Check(icon);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            UiMotion.Check(icon);
            var scales = new List<double> { icon.RenderTransform?.Value.M11 ?? 1 };
            for (var i = 0; i < 24; i++)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                scales.Add(icon.RenderTransform?.Value.M11 ?? 1);
                await Task.Delay(16, TestContext.Current.CancellationToken);
            }
            output.WriteLine($"Motion enabled: {UiMotion.Enabled}; scale range {scales.Min():F3} .. {scales.Max():F3}");
            if (UiMotion.Enabled) Assert.Contains(scales, s => Math.Abs(s - 1) > .001);
            Assert.Equal(1, scales[^1], 4);
            Assert.Equal(1, icon.Opacity);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DrawerReversesAndCanSkipMotionWithoutBlockingClicks()
    {
        var drawer = new Border { Opacity = 0, RenderTransform = TransformOperations.Parse("translateX(28px)") };
        var window = new Window { Content = drawer };
        try
        {
            window.Show();
            UiMotion.SlideDrawer(drawer, true, true);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            await Task.Delay(60, TestContext.Current.CancellationToken);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            var before = drawer.RenderTransform!.Value.M31;
            UiMotion.SlideDrawer(drawer, false, true);
            Assert.False(drawer.IsHitTestVisible);
            Assert.Equal(before, drawer.RenderTransform!.Value.M31, 2);
            UiMotion.SlideDrawer(drawer, true, false);
            Assert.Equal(0, drawer.RenderTransform!.Value.M31);
            Assert.True(drawer.IsHitTestVisible);
            Assert.True(drawer.IsEnabled);
            Assert.Equal(1, drawer.Opacity);
            UiMotion.SlideDrawer(drawer, false, false);
            Assert.Equal(28, drawer.RenderTransform!.Value.M31);
            Assert.Equal(0, drawer.Opacity);
            Assert.False(drawer.IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FileCheckWaitsForCompletionCallbackAndIgnoresLateProgress()
    {
        var dialog = new DialogDownloadManagerContent();
        var window = new Window { Content = dialog, Width = 600, Height = 400 };
        var callbacks = 0;
        List<string>? accepted = null;
        try
        {
            window.Show();
            await dialog.StartDownloadAsync([
                new DownloadFileTask { Name = "one", SavePath = "one", Url = "one" },
                new DownloadFileTask { Name = "two", SavePath = "two", Url = "two", OnComplete = _ => throw new IOException("failed") }
            ], (_, _, _) => Task.FromResult(true), files => { accepted = files; callbacks++; });
            dialog.SetTaskFailed("two");
            dialog.UpdateProgress("one", 7);
            dialog.UpdateProgress("two", 90);
            Assert.Equal(1, callbacks);
            Assert.Equal("one", Assert.Single(accepted!));
            window.UpdateLayout();
            var checks = dialog.GetVisualDescendants().OfType<FontIcon>().Where(x => x.Glyph == "\uE73E");
            Assert.Single(checks);
            var bars = dialog.GetVisualDescendants().OfType<DownloadBar>().ToArray();
            Assert.Equal(2, bars.Length);
            Assert.Equal(100, bars[0].Value);
            Assert.Equal(0, bars[1].Value);
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task HighWorkingSetStillRaisesAnAlertWithoutOptingIntoForcedCollection()
    {
        var config = new WatchConfig
        {
            MemoryThresholdMB = 0, EnableNetworkMonitoring = false, EnableCpuMonitoring = false,
            EnableThreadPoolMonitoring = false, EnableHandleMonitoring = false,
            EnableGcHeapMonitoring = false, EnableUiThreadMonitoring = false
        };
        Assert.False(config.EnableForcedGC);
        var alert = new TaskCompletionSource<WatchAlertEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var monitor = new WatchDog.WatchDog(config);
        monitor.AlertRaised += (_, args) => alert.TrySetResult(args);
        monitor.Start();
        var result = await alert.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        Assert.Equal(WatchMetricType.Memory, result.MetricType);
        Assert.Equal(WatchAlertLevel.Warning, result.Level);
    }
}
