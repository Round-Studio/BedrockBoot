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

            if (_totalBytes > 0)
                Console.WriteLine(
                    $@"进度: {downloaded}/{_totalBytes} bytes ({(double)downloaded / _totalBytes * 100:F2}%)");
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
