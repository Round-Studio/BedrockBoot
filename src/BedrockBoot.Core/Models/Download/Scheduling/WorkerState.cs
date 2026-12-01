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
///     一条下载连接（worker）的运行状态。速率由 <see cref="RateSampler" /> 写入，其余字段由归属线程写。
/// </summary>
internal sealed class WorkerState
{
    public WorkerState(int id, HttpClient client)
    {
        Id = id;
        Client = client;
    }

    public int Id { get; }

    /// <summary>每个连接独占一个 HttpClient，连接跨分块复用，避免每块都重新握手。</summary>
    public HttpClient Client { get; }

    /// <summary>累计写入字节，仅由 Interlocked 更新。</summary>
    public long BytesTotal;

    public long LastSampledBytes;

    public double EwmaRate;

    public double StallSeconds;

    public int Strikes;

    public int BlocksCompleted;

    public volatile InflightBlock? CurrentBlock;

    public long BlockStartedTicks;

    public void ResetSampling()
    {
        LastSampledBytes = Interlocked.Read(ref BytesTotal);
        EwmaRate = 0;
        StallSeconds = 0;
    }
}
