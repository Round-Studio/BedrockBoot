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

namespace BedrockBoot.Core.Models.Download.Scheduling;

/// <summary>
///     自适应并发下载的全部可调参数。阈值集中在这里，便于按实测结果调参。
/// </summary>
internal sealed class AdaptiveDownloadOptions
{
    /// <summary>小于该体积的文件直接单连接下载，不做并发探测。</summary>
    public const long SmallFileBypassBytes = 4L * 1024 * 1024;

    /// <summary>用户设置的最大连接数（设置页"最大连接数"）。</summary>
    public int MaxConcurrency { get; init; } = 4;

    /// <summary>起步连接数。IDM 一类下载器也从少量连接起步，再逐步翻倍。</summary>
    public int InitialConcurrency { get; init; } = 2;

    /// <summary>评估周期：每隔这段时间采样一次速率并做一次决策。</summary>
    public TimeSpan RampEpoch { get; init; } = TimeSpan.FromMilliseconds(800);

    /// <summary>新连接预热窗：刚建立的连接要先跑一会儿才有可用的速率样本。</summary>
    public TimeSpan ProbeWarmup { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>新增连接的平均产出至少要达到老连接平均速率的这个比例，才允许继续翻倍。</summary>
    public double MinGrowEfficiency { get; init; } = 0.5;

    /// <summary>新连接速率低于老连接中位数的这个比例时，判定为"连接受限"而非"带宽饱和"。</summary>
    public double LowQualityRatio { get; init; } = 0.4;

    /// <summary>带宽饱和后，总速率降至参考速率的这个比例时开始观察降速。</summary>
    public double SaturationReprobeRatio { get; init; } = 0.8;

    /// <summary>连续多少个低速采样后尝试新增一条连接。</summary>
    public int SaturationReprobeSamples { get; init; } = 3;

    /// <summary>预计剩余时间低于该值时不再增加连接（软暂停，后续变慢会重新考虑）。</summary>
    public TimeSpan EtaToGrow { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>停滞判定：速率低于中位数的这个比例……</summary>
    public double StallRatio { get; init; } = 0.15;

    /// <summary>……并持续这么久，才摘除该连接。</summary>
    public TimeSpan StallWindow { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>单个连接被摘除多少次后退休。</summary>
    public int MaxStrikes { get; init; } = 3;

    /// <summary>整个任务的摘除次数上限，避免在网络抖动时来回搬运数据。</summary>
    public int MaxDrops { get; init; } = 8;

    /// <summary>单个分块的最大重试次数（重试从断点续传，不重下已完成的字节）。</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>分块大小下限：太小会让 TTFB 与 206 头部开销占比过高。</summary>
    public long MinBlockSize { get; init; } = 4L * 1024 * 1024;

    /// <summary>分块大小上限：避免最后只剩一两个巨块、调度粒度太粗。</summary>
    public long MaxBlockSize { get; init; } = 64L * 1024 * 1024;

    /// <summary>分块总数约为「最大连接数 × 该系数」，保证整个爬升过程中队列有余量。</summary>
    public int BlocksPerConnection { get; init; } = 3;

    /// <summary>速率 EWMA 平滑系数（评估周期越长该值应越小）。</summary>
    public double SampleAlpha { get; init; } = 0.45;

    /// <summary>窃取的最小粒度：剩余量不足该值的两倍时不再切分，避免无意义的握手开销。</summary>
    public long MinStealBytes { get; init; } = 1L * 1024 * 1024;

    /// <summary>按文件体积与最大连接数推导分块大小。</summary>
    public long ResolveBlockSize(long fileSize)
    {
        var divisor = Math.Max(1, MaxConcurrency * BlocksPerConnection);
        var size = fileSize / divisor;
        if (size < MinBlockSize) size = MinBlockSize;
        if (size > MaxBlockSize) size = MaxBlockSize;
        if (size > fileSize) size = fileSize;
        return Math.Max(1, size);
    }
}
