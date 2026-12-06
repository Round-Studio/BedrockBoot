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
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(1000);

    private readonly object _lock = new();
    private readonly IProgress<DownloadProgress>? _progress;
    private readonly long _totalBytes;
    private long _downloadedBytes;
    private volatile bool _isReporting = true;
    private DateTimeOffset _lastReportTime;

    /// <summary>各下载线程自己上报的进度（编号 → 已下字节/区间总字节），用于分线程日志</summary>
    private readonly Dictionary<int, (long Downloaded, long Total)> _threadProgress = new();

    public ProgressManager(long totalBytes, IProgress<DownloadProgress>? progress)
    {
        _totalBytes = totalBytes;
        _progress = progress;
        _lastReportTime = DateTimeOffset.UtcNow;
    }

    public long DownloadedBytes => Interlocked.Read(ref _downloadedBytes);

    public void Add(long bytes)
    {
        Interlocked.Add(ref _downloadedBytes, bytes);
    }

    /// <summary>旧版固定分片在重试时会丢掉已下载的部分，需要把进度减回去。</summary>
    public void Subtract(long bytes)
    {
        Interlocked.Add(ref _downloadedBytes, -bytes);
    }

    /// <summary>
    ///     下载线程上报自己的进度（编号从 1 起），上报线程据此输出
    ///     「线程N 进度: x/y bytes (z%)」。没有线程上报时退回原来的总进度行。
    /// </summary>
    public void SetThreadProgress(int threadId, long downloaded, long total)
    {
        lock (_threadProgress)
        {
            _threadProgress[threadId] = (downloaded, total);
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

        var now = DateTimeOffset.UtcNow;
        if (!force && now - _lastReportTime < ReportInterval) return;

        lock (_lock)
        {
            if (!force && now - _lastReportTime < ReportInterval) return;
            _lastReportTime = now;

            var downloaded = Interlocked.Read(ref _downloadedBytes);
            _progress.Report(new DownloadProgress
            {
                TotalBytes = _totalBytes,
                DownloadedBytes = downloaded
            });

            if (_totalBytes <= 0) return;

            List<KeyValuePair<int, (long Downloaded, long Total)>>? threads;
            lock (_threadProgress)
            {
                threads = _threadProgress.Count > 0 ? _threadProgress.OrderBy(p => p.Key).ToList() : null;
            }

            // 多线程下载：每条连接输出自己的「线程N 进度: ...」（x/y 是该连接承担区间的进度）；
            // 单线程 / 流式下载没有线程上报，保持原来的总进度行
            if (threads is null)
            {
                Console.WriteLine(
                    $@"进度: {downloaded}/{_totalBytes} bytes ({(double)downloaded / _totalBytes * 100:F2}%)");
                return;
            }

            foreach (var (id, (threadDownloaded, threadTotal)) in threads)
                Console.WriteLine(threadTotal > 0
                    ? $@"线程{id} 进度: {threadDownloaded}/{threadTotal} bytes ({(double)threadDownloaded / threadTotal * 100:F2}%)"
                    : $@"线程{id} 进度: {threadDownloaded} bytes");
        }
    }

    public void ReportFinalProgress()
    {
        if (_progress == null) return;

        var downloaded = Interlocked.Read(ref _downloadedBytes);
        _progress.Report(new DownloadProgress
        {
            TotalBytes = _totalBytes,
            DownloadedBytes = _totalBytes > 0 ? _totalBytes : downloaded
        });
    }
}
