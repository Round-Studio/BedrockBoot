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

using System.Diagnostics;

namespace BedrockBoot.Core.Models.Download.Scheduling;

/// <summary>
///     每条连接的速率采样：按评估周期读取累计字节增量，做 EWMA 平滑。
///     一定用平滑值做决策，瞬时值抖动太大会让并发数来回横跳。
/// </summary>
internal sealed class RateSampler
{
    private readonly double _alpha;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Func<IReadOnlyList<WorkerState>> _source;
    private TimeSpan _last = TimeSpan.Zero;

    public RateSampler(double alpha, Func<IReadOnlyList<WorkerState>> source)
    {
        _alpha = Math.Clamp(alpha, 0.05, 0.9);
        _source = source;
    }

    public void Sample()
    {
        var now = _clock.Elapsed;
        var dt = (now - _last).TotalSeconds;
        if (dt < 0.05) return;
        _last = now;

        foreach (var worker in _source())
        {
            var total = Interlocked.Read(ref worker.BytesTotal);
            var delta = total - worker.LastSampledBytes;
            worker.LastSampledBytes = total;

            var instant = delta > 0 ? delta / dt : 0;
            worker.EwmaRate = worker.EwmaRate <= 0
                ? instant
                : worker.EwmaRate + _alpha * (instant - worker.EwmaRate);
        }
    }
}

/// <summary>决策所需的瞬时快照。</summary>
internal readonly record struct RateSnapshot(
    int Concurrency,
    double AggregateSpeed,
    long RemainingBytes,
    double Eta,
    bool AllBlocksClaimed,
    double OldWorkersMedianRate,
    double NewWorkersMedianRate)
{
    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
