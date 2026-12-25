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

namespace BedrockBoot.Core.Models.Download;

/// <summary>
///     线程安全的累计进度。多连接并发写入时累加字节，按固定间隔对外上报。
/// </summary>
internal sealed class ProgressManager
{
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(200);

    private readonly object _lock = new();
    private readonly IProgress<DownloadProgress>? _progress;
    private readonly long _totalBytes;
    private long _downloadedBytes;
    private volatile bool _isReporting = true;
    private long _lastLog = Environment.TickCount64;
    // 一个连接可连续处理多个块。按文件偏移保留已写入的区间，换连接时不丢失进度。
    private readonly SortedDictionary<long, (long Length, long LastWrite)> _segments = new();

    /// <summary>各下载线程自己上报的进度（编号 → 已下字节/区间总字节），用于分线程日志</summary>
    private readonly Dictionary<int, (long Downloaded, long Total)> _threadProgress = new();

    public ProgressManager(long totalBytes, IProgress<DownloadProgress>? progress)
    {
        _totalBytes = totalBytes;
        _progress = progress;
    }

    public long DownloadedBytes => Interlocked.Read(ref _downloadedBytes);

    public void RecordWrite(int threadId, long start, long downloaded, long total, int bytes)
    {
        lock (_lock)
        {
            Interlocked.Add(ref _downloadedBytes, bytes);
            if (_progress == null) return;
            _segments[start] = (downloaded, downloaded < total ? Environment.TickCount64 : -1);
            _threadProgress[threadId] = (downloaded, total);
        }
    }

    // 固定分片重试会重新创建分片文件，自适应模式续传则保留已写入的前缀。
    public void ResetPart(int threadId, long start, long downloaded)
    {
        lock (_lock)
        {
            Interlocked.Add(ref _downloadedBytes, -downloaded);
            _segments.Remove(start);
            _threadProgress.Remove(threadId);
        }
    }

    public async Task StartReportingAsync(CancellationToken cancellationToken)
    {
        if (_progress == null) return;

        while (_isReporting && !cancellationToken.IsCancellationRequested)
            try
            {
                await Task.Delay(ReportInterval, cancellationToken).ConfigureAwait(false);
                ReportProgress();
            }
            catch (TaskCanceledException)
            {
                break;
            }
    }

    public void StopReporting()
    {
        _isReporting = false;
    }

    public void ReportProgress(bool force = false)
    {
        if (_progress == null) return;

        DownloadProgress snapshot;
        KeyValuePair<int, (long Downloaded, long Total)>[]? threads = null;
        lock (_lock)
        {
            if (!_isReporting) return;
            var now = Environment.TickCount64;
            snapshot = new DownloadProgress
            {
                TotalBytes = _totalBytes,
                DownloadedBytes = DownloadedBytes,
                Segments = _segments.Select(pair => new DownloadSegment(pair.Key, pair.Value.Length,
                    pair.Value.LastWrite >= 0 && now - pair.Value.LastWrite < 500)).ToArray()
            };

            if (force || now - _lastLog >= 1000)
            {
                _lastLog = now;
                threads = _threadProgress.OrderBy(p => p.Key).ToArray();
            }
        }

        _progress.Report(snapshot);
        if (threads == null) return;
        foreach (var (id, (threadDownloaded, threadTotal)) in threads)
            Console.WriteLine(threadTotal > 0
                ? $@"线程{id} 进度: {threadDownloaded}/{threadTotal} bytes ({(double)threadDownloaded / threadTotal * 100:F2}%)"
                : $@"线程{id} 进度: {threadDownloaded} bytes");
    }

    public void ReportFinalProgress()
    {
        if (_progress == null) return;
        _progress.Report(new DownloadProgress
        {
            TotalBytes = _totalBytes,
            DownloadedBytes = DownloadedBytes,
            Segments = [new DownloadSegment(0, DownloadedBytes, false)]
        });
    }
}
