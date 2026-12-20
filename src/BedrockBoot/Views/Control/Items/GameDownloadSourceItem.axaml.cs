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
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Download;
using System.Threading;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using BedrockBoot.Models.Style;
using BedrockBoot.Standard.Entity.Info;

namespace BedrockBoot.Views.Control.Items;

public partial class GameDownloadSourceItem : UserControl
{
    public GameDownloadSourceItem()
    {
        InitializeComponent();
    }

    public GameDownloadSourceItem(GameDownloadUrlInfo info) : this()
    {
        GameDownloadUrlInfo = info;
        SourceHost.Text = info.Host;
        SourceUrl.Text = info.Url;
    }

    private static I18nManager i18n => I18nManager.Instance;

    public GameDownloadUrlInfo GameDownloadUrlInfo { get; set; } = null!;

    // 排序后显示位置与原始源列表不再对应，始终从选中行取地址。
    internal static GameDownloadUrlInfo? GetSelectedSource(ListBox list) =>
        list.SelectedItem is ListBoxItem { Content: GameDownloadSourceItem item } ? item.GameDownloadUrlInfo : null;

    internal static async Task PopulateAsync(ListBox list, IReadOnlyList<GameDownloadUrlInfo> sources,
        Action onReady, Thickness padding = default, Thickness margin = default,
        Func<GameDownloadSourceItem, Task<bool>>? probe = null, Action<int>? onFailure = null)
    {
        var failureCount = 0;
        var rows = new List<ListBoxItem>();
        foreach (var source in sources)
        {
            var item = new GameDownloadSourceItem(source) { Margin = margin };
            var row = new ListBoxItem { Content = item, IsEnabled = false };
            if (padding != default) row.Padding = padding;
            list.Items.Add(row);
            rows.Add(row);
        }

        // 先添加所有行，避免同步失败的线路排在尚未添加的线路之前。
        await Task.WhenAll(rows.ConvertAll(ProbeAsync));

        async Task ProbeAsync(ListBoxItem row)
        {
            var item = (GameDownloadSourceItem)row.Content!;
            var success = await (probe?.Invoke(item) ?? item.OnPingAsync());
            if (!list.Items.Contains(row)) return;
            if (!success)
            {
                list.Items.Remove(row);
                list.Items.Add(row);
                onFailure?.Invoke(++failureCount);
            }
            row.IsEnabled = true;
            if (success && list.SelectedItem == null)
                list.SelectedItem = row;
            if (list.SelectedItem != null) onReady();
        }
    }

    private async Task<bool> OnPingAsync()
    {
        LatencyBox.IsVisible = false;
        PingBox.Text = i18n["Download.Source.Testing"];
        PingBox.SetNetworkStatus(NetworkStatus.Caution);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var downloader = new MultiThreadDownloader();
            var sample = await downloader.ProbeGameSourceAsync(GameDownloadUrlInfo.Url, timeout.Token);
            UpdateSpeedUI(sample.BytesRead, sample.ReadTime, sample.Latency);
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Speed test error for {GameDownloadUrlInfo.Host}: {ex.Message}");
            PingBox.SetNetworkStatus(NetworkStatus.Critical);
            PingBox.Text = ex is HttpRequestException { StatusCode: { } status }
                ? $"{i18n["Download.Source.Failed"]} (HTTP {(int)status})"
                : i18n["Download.Source.Failed"];
            return false;
        }
    }

    internal void UpdateSpeedUI(int bytesRead, TimeSpan readTime, TimeSpan latency)
    {
        var elapsedMs = (long)latency.TotalMilliseconds;
        LatencyBox.Text = $"{elapsedMs} ms";
        LatencyBox.SetNetworkStatus(NetworkStatusStyle.ForLatency(elapsedMs, true));
        LatencyBox.IsVisible = true;

        var speedBps = bytesRead / Math.Max(readTime.TotalSeconds, TimeSpan.FromTicks(1).TotalSeconds);
        PingBox.Text = speedBps >= 1024 * 1024 ? $"{speedBps / (1024 * 1024):F2} MB/s"
            : speedBps >= 1024 ? $"{speedBps / 1024:F2} KB/s"
            : $"{speedBps:F0} B/s";
        PingBox.SetNetworkStatus(NetworkStatusStyle.ForSpeed(speedBps));
    }
}
