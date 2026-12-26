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

    internal void Report(string name, double percent, string key, DownloadProgress? transfer = null)
    {
        void Update()
        {
            if (_closed || cancellation.IsCancellationRequested || !_rows.TryGetValue(name, out var row)) return;
            if (row.Value >= 100 || percent < row.Value) return;
            _sum += percent - row.Value;
            row.Value = percent;
            row.Percent.Text = $"{percent:F0}%";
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
            var success = !cancellation.IsCancellationRequested && _rows.Values.All(r => r.Value >= 100);
            var key = success ? "Task.LeviModInstall.Status.Completed" : cancellation.IsCancellationRequested
                ? "Integration.Cancelled" : "Download.Mgr.Status.Failed";
            _card!.UpdatePackProgress(success ? 100 : _card.Progress, I18nManager.Instance[key], true);
            GlobalModel.TaskManager.RemoveTask(_id);
        });
    }
}
