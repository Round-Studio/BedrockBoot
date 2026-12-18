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
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.Control.Items;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class GameDownloadSourceTests
{
    private static GameDownloadUrlInfo Source(string name) => new() { Host = name, Url = $"https://{name}/package" };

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
