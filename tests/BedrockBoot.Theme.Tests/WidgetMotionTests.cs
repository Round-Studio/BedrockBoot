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
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using BedrockBoot.Models.Search;
using BedrockBoot.Views.Control.Widgets;
using BedrockBoot.Views.Control.Widgets.Search;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class WidgetMotionTests
{
    [AvaloniaFact]
    public void SearchOnlyEntersWhenSwitchingBetweenResultsAndEmptyState()
    {
        var overlay = new SearchOverlay();
        var empty = overlay.FindControl<StackPanel>("EmptyBox")!;
        var list = overlay.FindControl<ListBox>("ResultList")!;
        var result = new SearchResult { Title = "Second" };

        Assert.False(list.IsVisible);
        Assert.True(empty.IsVisible);
        Assert.Null(overlay.UpdateResults("", []));
        Assert.Same(list, overlay.UpdateResults("first", [new SearchResult { Title = "First" }]));
        Assert.True(list.IsVisible);
        Assert.False(empty.IsVisible);
        Assert.Null(overlay.UpdateResults("second", [result]));
        Assert.Same(result, list.SelectedItem);

        Assert.Same(empty, overlay.UpdateResults("missing", []));
        Assert.False(list.IsVisible);
        Assert.True(empty.IsVisible);
        Assert.Null(overlay.UpdateResults("", []));
    }

    [AvaloniaFact]
    public async Task RepeatedCopyClicksRestoreTheOriginalIconAfterTheLastSuccess()
    {
        var box = new CopyTextBox { Text = "first" };
        var window = new Window { Content = box };
        try
        {
            window.Show();
            var button = box.FindControl<Button>("CopyButton")!;
            var icon = Assert.IsType<FontIcon>(button.Content);
            Assert.Equal("\uE8C8", icon.Glyph);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("\uE73E", icon.Glyph);
            box.Text = "second";
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("second", await window.Clipboard!.TryGetTextAsync());
            Assert.Equal("\uE73E", icon.Glyph);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (icon.Glyph == "\uE73E") await Task.Delay(20, timeout.Token);
            Assert.Same(icon, button.Content);
            Assert.Equal("\uE8C8", icon.Glyph);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FailedAndDetachedCopiesCannotLeaveOrRestoreStaleSuccessFeedback()
    {
        var box = new CopyTextBox { Text = "seed" };
        var window = new Window { Content = box };
        try
        {
            window.Show();
            var icon = box.FindControl<FontIcon>("CopyIcon")!;
            var delayed = new TaskCompletionSource();
            var oldCopy = box.CopyAsync(_ => delayed.Task);
            await box.CopyAsync(_ => Task.CompletedTask);
            Assert.Equal("\uE73E", icon.Glyph);
            await box.CopyAsync(_ => Task.FromException(new IOException("Clipboard busy")));
            delayed.SetResult();
            await oldCopy;
            Assert.Equal("\uE8C8", icon.Glyph);

            await box.CopyAsync(_ => Task.CompletedTask);
            Assert.Equal("\uE73E", icon.Glyph);
            var pending = new TaskCompletionSource();
            var copy = box.CopyAsync(_ => pending.Task);
            window.Content = null;
            window.UpdateLayout();
            Assert.Equal("\uE8C8", icon.Glyph);
            window.Content = box;
            window.UpdateLayout();
            pending.SetResult();
            await copy;
            Assert.Equal("\uE8C8", icon.Glyph);
        }
        finally
        {
            window.Close();
        }
    }
}
