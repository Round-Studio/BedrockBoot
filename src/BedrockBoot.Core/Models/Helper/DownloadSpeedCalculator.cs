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

using System.Collections.Generic;
using System.Diagnostics;

namespace BedrockBoot.Core.Models.Helper;

public class DownloadSpeedCalculator
{
    private const int SampleIntervals = 5;
    private readonly Queue<(long Bytes, long Timestamp)> _speedSamples = new();
    private long _lastBytesReceived;

    public DownloadSpeedCalculator()
    {
        Reset();
    }

    public void Reset()
    {
        _lastBytesReceived = 0;
        _speedSamples.Clear();
        _speedSamples.Enqueue((0, Stopwatch.GetTimestamp()));
    }

    /// <summary>
    ///     更新下载进度并计算速度
    /// </summary>
    /// <param name="totalBytesReceived">已接收的总字节数</param>
    /// <param name="totalBytesToReceive">总字节数</param>
    /// <returns>下载速度（字节/秒）</returns>
    public double UpdateSpeed(long totalBytesReceived, long totalBytesToReceive)
    {
        var now = Stopwatch.GetTimestamp();
        // 分片重试可能使累计字节数回退，从当前进度重新采样。
        if (totalBytesReceived < _lastBytesReceived)
            _speedSamples.Clear();

        _lastBytesReceived = totalBytesReceived;
        _speedSamples.Enqueue((totalBytesReceived, now));
        if (_speedSamples.Count > SampleIntervals + 1)
            _speedSamples.Dequeue();

        var first = _speedSamples.Peek();
        var seconds = Stopwatch.GetElapsedTime(first.Timestamp, now).TotalSeconds;
        return seconds > 0 ? (totalBytesReceived - first.Bytes) / seconds : 0;
    }
}
