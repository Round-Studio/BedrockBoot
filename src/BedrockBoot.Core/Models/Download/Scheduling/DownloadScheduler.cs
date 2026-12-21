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

using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Core.Models.Download.Scheduling;

/// <summary>
///     自适应并发下载调度器。
///     结构：块队列（BlockAllocator）+ 在途登记（InflightRegistry）+ N 个连接（WorkerState）+ 爬升决策（RampController）。
///     所有连接共享一个预分配文件的绝对偏移写入，因此不再有合并阶段，区间也可以随时切分。
/// </summary>
internal sealed class DownloadScheduler : IDisposable
{
    private readonly BlockAllocator _allocator;
    private readonly int _bufferSize;
    private readonly Func<HttpClient> _clientFactory;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _shutdown;
    private readonly CancellationToken _ct;
    private readonly long _fileSize;
    private readonly SafeFileHandle _handle;
    private readonly InflightRegistry _inflight = new();
    private readonly AdaptiveDownloadOptions _options;
    private readonly ProgressManager _progress;
    private readonly RampController _ramp;
    private readonly RateSampler _sampler;
    private readonly Uri _uri;
    private readonly List<Task> _workerTasks = new();
    private readonly List<WorkerState> _workers = new();

    private int _drops;
    private int _nextWorkerId;
    private long _outstanding;
    private RampDecision _lastDecision = RampDecision.Hold;

    private DownloadScheduler(Uri uri, long fileSize, int bufferSize, AdaptiveDownloadOptions options,
        Func<HttpClient> clientFactory, ProgressManager progress, SafeFileHandle handle,
        CancellationToken cancellationToken)
    {
        _uri = uri;
        _fileSize = fileSize;
        _bufferSize = bufferSize;
        _options = options;
        _clientFactory = clientFactory;
        _progress = progress;
        _handle = handle;
        _shutdown = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ct = _shutdown.Token;

        var initial = Math.Clamp(options.InitialConcurrency, 1, options.MaxConcurrency);
        _allocator = new BlockAllocator(fileSize, initial);
        _ramp = new RampController(options, initial, TimeSpan.Zero);
        _sampler = new RateSampler(options.SampleAlpha, () => _workers);

        Console.WriteLine(
            $@"[下载] 动态区间调度：文件 {fileSize} bytes，" +
            $"起步 {initial} 条连接，上限 {options.MaxConcurrency} 条");
    }

    private long Downloaded => _progress.DownloadedBytes;

    public void Dispose()
    {
        foreach (var worker in _workers) worker.Client.Dispose();
        _shutdown.Dispose();
    }

    public static async Task RunAsync(Uri uri, string filePath, long fileSize, int maxConcurrency, int bufferSize,
        Func<HttpClient> clientFactory, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var partPath = filePath + ".part";
        TryDelete(partPath);

        var options = new AdaptiveDownloadOptions { MaxConcurrency = Math.Clamp(maxConcurrency, 1, 32) };

        try
        {
            using (var stream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.Read,
                       1 << 16, FileOptions.Asynchronous))
            {
                // 预分配：整份文件一次性占位，各连接按绝对偏移写入，省掉合并阶段
                stream.SetLength(fileSize);

                using var scheduler = new DownloadScheduler(uri, fileSize, bufferSize, options, clientFactory,
                    new ProgressManager(fileSize, progress), stream.SafeFileHandle, cancellationToken);

                await scheduler.ExecuteAsync().ConfigureAwait(false);

                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(true);
            }

            var actual = new FileInfo(partPath).Length;
            if (actual != fileSize)
                throw new RangeNotHonoredException($"下载结果长度不符（{actual}，应为 {fileSize}），已丢弃不完整文件");

            File.Move(partPath, filePath, true);
            Console.WriteLine($@"[下载] 完成，已保存到 {filePath}");
        }
        catch
        {
            TryDelete(partPath);
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"删除文件失败 {path}: {ex.Message}");
        }
    }

    private async Task ExecuteAsync()
    {
        var reporting = _progress.StartReportingAsync(_ct);
        try
        {
            await RunWorkersAsync().ConfigureAwait(false);
            _ct.ThrowIfCancellationRequested();
            await DrainRemainderAsync().ConfigureAwait(false);
        }
        finally
        {
            _progress.StopReporting();
            try
            {
                await reporting.ConfigureAwait(false);
            }
            catch
            {
                // 取消时进度上报任务会抛出，忽略
            }
        }

        // 取消是正常路径，不能被下面的完整性校验误判成"文件损坏"
        _ct.ThrowIfCancellationRequested();

        // 每个字节必须恰好写入一次，缺一块就说明调度出错，不能把坏文件交出去
        if (Downloaded != _fileSize)
            throw new RangeNotHonoredException(
                $"下载结果字节数不符（{Downloaded}，应为 {_fileSize}），已丢弃不完整文件");

        _progress.ReportFinalProgress();
    }

    private async Task RunWorkersAsync()
    {
        try
        {
            Spawn(_ramp.Concurrency);
            await SuperviseAsync().ConfigureAwait(false);
        }
        catch
        {
            // 启动或监督失败时中断已启动的连接，再释放它们共用的文件。
            await _shutdown.CancelAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            await Task.WhenAll(_workerTasks).ConfigureAwait(false);
        }
    }

    /// <summary>监督循环：采样速率 → 决定是否翻倍并发 → 处理停滞连接。</summary>
    private async Task SuperviseAsync()
    {
        while (!_ct.IsCancellationRequested)
        {
            if (Downloaded >= _fileSize) return;

            // 任一区间重试耗尽时文件已无法完成。中止剩余连接，再交给 WhenAll 抛出真实原因。
            if (_workerTasks.Any(t => t.IsFaulted))
            {
                await _shutdown.CancelAsync().ConfigureAwait(false);
                return;
            }

            if (_workerTasks.All(t => t.IsCompleted)) return;
            if (_allocator.IsEmpty && Interlocked.Read(ref _outstanding) == 0) return;

            await Task.Delay(_options.RampEpoch, _ct).ConfigureAwait(false);

            _sampler.Sample();
            var snapshot = BuildSnapshot();
            var decision = _ramp.Evaluate(snapshot, _clock.Elapsed);

            switch (decision)
            {
                case RampDecision.Spawn when _ramp.PendingAdd > 0:
                    Console.WriteLine(
                        $@"[下载] 并发 {snapshot.Concurrency} → {_ramp.Concurrency}（聚合 {FormatSpeed(snapshot.AggregateSpeed)}，" +
                        $"预计剩余 {snapshot.Eta:F0}s）");
                    Spawn(_ramp.PendingAdd);
                    break;
                case RampDecision.PausedByEta:
                case RampDecision.PausedBySaturation:
                case RampDecision.StopQualityLimited:
                case RampDecision.StopNotEnoughData:
                    // 只在状态切换时打日志，避免每个评估周期刷屏
                    if (decision != _lastDecision)
                        Console.WriteLine(
                            $@"[下载] {Describe(decision)}（{_ramp.LastReason}），当前 {_ramp.Concurrency} 条连接");
                    break;
            }

            _lastDecision = decision;

            ApplyStallPolicy(snapshot);
        }
    }

    private RateSnapshot BuildSnapshot()
    {
        var oldRates = new List<double>();
        var newRates = new List<double>();
        double aggregate = 0;

        foreach (var worker in _workers)
        {
            if (worker.CurrentBlock is null) continue;
            var rate = worker.EwmaRate;
            aggregate += rate;
            if (worker.Id < _ramp.NewWorkerFrom) oldRates.Add(rate);
            else newRates.Add(rate);
        }

        var remaining = Math.Max(0, _fileSize - Downloaded);
        var eta = remaining / Math.Max(1.0, aggregate);

        return new RateSnapshot(
            _workers.Count(w => w.CurrentBlock is not null),
            aggregate,
            remaining,
            eta,
            _allocator.IsEmpty && !_inflight.CanSplit(_options.MinStealBytes),
            RateSnapshot.Median(oldRates),
            RateSnapshot.Median(newRates));
    }

    /// <summary>某条连接持续远低于中位数速率时摘除它，未完成的区间切块还给队列。</summary>
    private void ApplyStallPolicy(in RateSnapshot snapshot)
    {
        if (_drops >= _options.MaxDrops) return;

        var rates = _workers.Where(w => w.CurrentBlock is not null).Select(w => w.EwmaRate).ToList();
        if (rates.Count < 2) return;

        var median = RateSnapshot.Median(rates);
        if (median <= 0) return;

        foreach (var worker in _workers)
        {
            var block = worker.CurrentBlock;
            if (block is null) continue;

            // 刚拿到块的前几秒不判，等速率样本稳定
            if (_clock.Elapsed - TimeSpan.FromTicks(worker.BlockStartedTicks) < _options.StallWindow) continue;

            if (worker.EwmaRate >= _options.StallRatio * median)
            {
                worker.StallSeconds = 0;
                continue;
            }

            worker.StallSeconds += _options.RampEpoch.TotalSeconds;
            if (worker.StallSeconds < _options.StallWindow.TotalSeconds) continue;

            worker.StallSeconds = 0;
            worker.Strikes++;
            _drops++;

            Console.WriteLine(
                $@"[下载] 连接 {worker.Id} 速率仅 {FormatSpeed(worker.EwmaRate)}（中位数 {FormatSpeed(median)}），" +
                $@"摘除并归还剩余 {block.Remaining} bytes");

            block.RequestDrop();
        }
    }

    private void Spawn(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var worker = new WorkerState(_nextWorkerId++, _clientFactory());
            _workers.Add(worker);
            _workerTasks.Add(RunWorkerAsync(worker));
        }
    }

    /// <summary>连接主循环：抢块 → 下载 → 再抢；没活且全局也没有在途区间时退出。</summary>
    private async Task RunWorkerAsync(WorkerState worker)
    {
        try
        {
            while (true)
            {
                _ct.ThrowIfCancellationRequested();

                if (!_allocator.TryTake(out var range))
                {
                    // 队列空了就去接管别人没下完的后半段（IDM 的"填充"行为）
                    var stolen = _inflight.TrySteal(worker.Id, _options.MinStealBytes);

                    if (stolen is null)
                    {
                        if (_allocator.IsEmpty && Interlocked.Read(ref _outstanding) == 0) return;
                        await Task.Delay(50, _ct).ConfigureAwait(false);
                        continue;
                    }

                    range = stolen.Value;
                    Console.WriteLine($@"[下载] 连接 {worker.Id} 接管未完成的区间 {range.Start}-{range.End}");
                }

                if (!await RunBlockAsync(worker, range).ConfigureAwait(false)) return;
            }
        }
        catch (OperationCanceledException)
        {
            // 全局取消
        }
        catch (RangeNotHonoredException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"[下载] 连接 {worker.Id} 异常退出：{ex.Message}");
            throw;
        }
    }

    /// <summary>下载一个区间。返回 false 表示该连接应当退休。</summary>
    private async Task<bool> RunBlockAsync(WorkerState worker, BlockRange range)
    {
        using var block = new InflightBlock(worker.Id, range, _ct);
        worker.CurrentBlock = block;
        worker.BlockStartedTicks = _clock.Elapsed.Ticks;
        _inflight.Add(block);
        Interlocked.Increment(ref _outstanding);

        var returnRemainder = false;
        try
        {
            for (var attempt = 0;; attempt++)
                try
                {
                    await DownloadRangeAsync(worker, block).ConfigureAwait(false);
                    worker.BlocksCompleted++;
                    return true;
                }
                catch (RangeNotHonoredException)
                {
                    // 协议级问题，重试没有意义，交给上层回退单线程
                    throw;
                }
                catch (OperationCanceledException) when (block.Dropped && !_ct.IsCancellationRequested)
                {
                    returnRemainder = true;
                    return worker.Strikes < _options.MaxStrikes;
                }
                catch (OperationCanceledException)
                {
                    // 全局取消：不要再重试，直接向上抛
                    throw;
                }
                catch (Exception ex) when (attempt < _options.MaxRetries && DownloadHttp.IsTransient(ex))
                {
                    // 断点续传式重试：从游标继续，已落盘的字节不重下
                    Console.WriteLine(
                        $@"[下载] 连接 {worker.Id} 区间 {block.Cursor}-{block.End} 第 {attempt + 1} 次重试：{ex.Message}");
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt)), _ct)
                        .ConfigureAwait(false);
                }
        }
        finally
        {
            worker.CurrentBlock = null;
            _inflight.Remove(block);
            if (returnRemainder)
            {
                // 退出登记表后 End 已经固定，归还的区间与任何已切走的尾部都不重叠。
                var remainder = new BlockRange(block.Cursor, block.End);
                _allocator.Return(remainder);
                Console.WriteLine(
                    $@"[下载] 连接 {worker.Id} 已被摘除，归还区间 {remainder.Start}-{remainder.End}（第 {worker.Strikes} 次）");
            }
            Interlocked.Decrement(ref _outstanding);
        }
    }

    private async Task DownloadRangeAsync(WorkerState worker, InflightBlock block)
    {
        var token = block.Token;
        var from = block.Cursor;
        var to = block.End;
        if (to < from) return;

        using var request = new HttpRequestMessage(HttpMethod.Get, _uri);
        request.Headers.Range = new RangeHeaderValue(from, to);

        using var response = await DownloadHttp.SendAsync(worker.Client, request, token).ConfigureAwait(false);
        DownloadHttp.EnsureRangeResponse(response);

        // 分段必须由服务器以 206 + 匹配的 Content-Range 回应；否则拼出来的文件必坏
        if (response.StatusCode != HttpStatusCode.PartialContent)
            throw new RangeNotHonoredException(
                $"服务器未按 Range 返回（HTTP {(int)response.StatusCode}，请求 {from}-{to}）");

        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange is null || contentRange.From != from || contentRange.To != to ||
            contentRange.Length is { } length && length != _fileSize)
            throw new RangeNotHonoredException(
                $"Content-Range 不符（请求 {from}-{to}，返回 {contentRange?.ToString() ?? "空"}）");

        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader = new DownloadReader(stream, token);
        var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize);

        try
        {
            while (block.Remaining > 0)
            {
                // 另一连接可能已接管尾部。避免在新边界处继续等待原响应。
                var count = (int)Math.Min(block.Remaining, _bufferSize);
                if (count <= 0) break;
                var read = await reader.ReadAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
                if (read <= 0) break;

                await block.Gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var cursor = block.Cursor;
                    var end = block.End;
                    if (cursor > end) break; // 尾部已被别的连接接管

                    var allowed = (int)Math.Min(read, end - cursor + 1);
                    await RandomAccess.WriteAsync(_handle, buffer.AsMemory(0, allowed), cursor, token)
                        .ConfigureAwait(false);

                    block.Advance(allowed);
                    Interlocked.Add(ref worker.BytesTotal, allowed);
                    // 编号从 1 起；自适应调度没有固定区间，x/y 是当前在途块的进度
                    _progress.RecordWrite(worker.Id + 1, block.Start,
                        block.Cursor - block.Start, block.End - block.Start + 1, allowed);

                    if (allowed < read) break; // 写到窃取边界，收工
                }
                finally
                {
                    block.Gate.Release();
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        // 206 且 Content-Range 正确，但数据没传完：属于可重试的网络问题，从游标续传
        if (block.Cursor <= block.End)
            throw new HttpRequestException($"连接提前结束（进度 {block.Cursor - block.Start}/{block.Remaining}）");
    }

    /// <summary>
    ///     兜底：正常路径下不会触发。若某个区间因为连接退休被留在队列里，这里单线程补齐，
    ///     保证"每个字节恰好写一次"的不变式成立。
    /// </summary>
    private async Task DrainRemainderAsync()
    {
        if (Downloaded >= _fileSize) return;

        using var client = _clientFactory();
        var worker = new WorkerState(-1, client);

        while (_allocator.TryTake(out var range))
        {
            _ct.ThrowIfCancellationRequested();
            using var block = new InflightBlock(-1, range, _ct);
            await DownloadRangeAsync(worker, block).ConfigureAwait(false);
        }
    }

    private static string Describe(RampDecision decision)
    {
        return decision switch
        {
            RampDecision.PausedByEta => "暂缓增加连接",
            RampDecision.PausedBySaturation => "暂缓增加连接：带宽已饱和",
            RampDecision.StopQualityLimited => "停止增加连接：新连接被限速",
            RampDecision.StopNotEnoughData => "停止增加连接：剩余数据不足",
            _ => "保持当前连接数"
        };
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond < 1024) return $"{bytesPerSecond:F0} B/s";
        if (bytesPerSecond < 1024 * 1024) return $"{bytesPerSecond / 1024:F1} KB/s";
        return $"{bytesPerSecond / 1024 / 1024:F2} MB/s";
    }
}
