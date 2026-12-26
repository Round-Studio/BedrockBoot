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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Views.TaskItem;

// 整个批次只入队一次；后续解析出的依赖只在同一张卡片上追加行。
internal sealed class IntegrationModTasks(CancellationTokenSource cancellation, IProgress<IntegrationProgress>? parent)
    : IAsyncDisposable
{
    private sealed record Row(DownloadBar Bar, TextBlock Status, TextBlock Percent)
    {
        public double Value { get; set; }
    }

    private readonly Dictionary<string, Row> _rows = new(StringComparer.OrdinalIgnoreCase);
    private TaskInstallLeviModItem? _card;
    private string? _id;
    private double _sum;
    private bool _closed;
    private bool _succeeded;

    public void MarkSucceeded() => _succeeded = true;

    internal async Task RegisterAsync(IEnumerable<string> names)
    {
        var pending = names.ToArray();
        if (pending.Length == 0) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            cancellation.Token.ThrowIfCancellationRequested();
            _card ??= TaskInstallLeviModItem.CreateForPack(cancellation);
            foreach (var name in pending)
            {
                if (_rows.ContainsKey(name)) continue;
                var title = new TextBlock { Text = name, FontSize = 12, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(title, name);
                var status = new TextBlock
                {
                    Text = I18nManager.Instance["Integration.Queued"], FontSize = 12, MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis, Opacity = .75
                };
                var percent = new TextBlock { Text = "0%", FontSize = 12, MinWidth = 42, TextAlignment = TextAlignment.Right };
                var bar = new DownloadBar();
                Grid.SetColumn(status, 1);
                Grid.SetColumn(percent, 2);
                var labels = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 8,
                    Children = { title, status, percent } };
                _card.ModProgressList.Children.Add(new StackPanel { Spacing = 3, Children = { labels, bar } });
                _rows.Add(name, new Row(bar, status, percent));
            }
            _id ??= GlobalModel.TaskManager.AddTask(_card);
        });
    }

    internal void Complete(string name) => Report(name, 100, "Task.LeviModInstall.Status.Completed", completed: true);

    internal void Report(string name, double percent, string key, DownloadProgress? transfer = null, bool completed = false)
    {
        void Update()
        {
            if (_closed || cancellation.IsCancellationRequested || !_rows.TryGetValue(name, out var row)) return;
            if (row.Value >= 100 || percent < row.Value) return;
            _sum += percent - row.Value;
            row.Value = percent;
            if (completed) TaskSuccessCard.CompleteRow(row.Percent);
            else row.Percent.Text = $"{percent:F0}%";
            var status = I18nManager.Instance[key];
            if (row.Status.Text != status)
            {
                row.Status.Text = status;
                ToolTip.SetTip(row.Status, status);
            }
            row.Bar.IsIndeterminate = transfer is { TotalBytes: <= 0 };
            if (!row.Bar.IsIndeterminate) row.Bar.Value = percent;
            var overall = Math.Max(_card!.Progress, Math.Min(99, _sum / _rows.Count));
            var text = $"{name} · {status}";
            _card.UpdatePackProgress(overall, text);
            parent?.Report(new(20 + overall * .79, text));
        }
        if (Dispatcher.UIThread.CheckAccess()) Update();
        else Dispatcher.UIThread.Post(Update);
    }

    internal IProgress<DownloadProgress> Transfer(string name, string key, double start, double range) =>
        new TransferProgress(p => Report(name, start + range * p.ProgressPercentage / 100, key, p));

    private sealed class TransferProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    public async ValueTask DisposeAsync()
    {
        if (_id == null) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _closed = true;
            var success = _succeeded && !cancellation.IsCancellationRequested;
            var key = success ? "Task.LeviModInstall.Status.Completed" : cancellation.IsCancellationRequested
                ? "Integration.Cancelled" : "Download.Mgr.Status.Failed";
            _card!.UpdatePackProgress(success ? 100 : _card.Progress, I18nManager.Instance[key], true);
            GlobalModel.TaskManager.RemoveTask(_id, success);
        });
    }
}
