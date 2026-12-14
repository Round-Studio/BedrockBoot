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
///     在途区间。游标之前的数据已经落盘，游标之后仍属于本连接；
///     空闲连接可以把它从中间切开、拿走后半段（IDM 的"填充"行为）。
///     所有对 Cursor/End 的读写都在 <see cref="Gate" /> 内完成，避免与窃取竞争。
/// </summary>
internal sealed class InflightBlock : IDisposable
{
    private readonly CancellationTokenSource _cts;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _cursor;
    private long _end;

    public InflightBlock(int workerId, BlockRange range, CancellationToken globalToken)
    {
        WorkerId = workerId;
        Start = range.Start;
        _cursor = range.Start;
        _end = range.End;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(globalToken);
    }

    public int WorkerId { get; }

    public long Start { get; }

    public SemaphoreSlim Gate => _gate;

    public CancellationToken Token => _cts.Token;

    /// <summary>下一个待写入的绝对偏移。</summary>
    public long Cursor => Volatile.Read(ref _cursor);

    /// <summary>本连接承诺下载到的绝对偏移（可被窃取缩小）。</summary>
    public long End => Volatile.Read(ref _end);

    public long Remaining => Math.Max(0, End - Cursor + 1);

    public bool Dropped => _cts.IsCancellationRequested;

    public void Dispose()
    {
        _cts.Dispose();
        _gate.Dispose();
    }

    /// <summary>推进游标。只能在持有 <see cref="Gate" /> 时调用。</summary>
    public void Advance(int count)
    {
        Volatile.Write(ref _cursor, Volatile.Read(ref _cursor) + count);
    }

    /// <summary>缩小承诺终点并返回旧值。只能在持有 <see cref="Gate" /> 时调用。</summary>
    public long ShrinkTo(long newEnd)
    {
        return Interlocked.Exchange(ref _end, newEnd);
    }

    /// <summary>请求摘除本连接（由调度器调用，会中断正在进行的请求）。</summary>
    public void RequestDrop()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 区间已经结束，忽略
        }
    }
}
