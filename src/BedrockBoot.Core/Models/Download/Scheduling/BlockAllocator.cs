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

using System.Collections.Concurrent;

namespace BedrockBoot.Core.Models.Download.Scheduling;

/// <summary>待下载的字节区间，闭区间 [Start, End]。</summary>
internal readonly record struct BlockRange(long Start, long End)
{
    public long Length => End - Start + 1;

    public bool IsEmpty => End < Start;
}

/// <summary>
///     分块分配器：把文件按固定块大小切开，worker 用原子游标抢块。
///     被摘除/让出的区间走独立的优先队列，会先于顺序块被取走。
/// </summary>
internal sealed class BlockAllocator
{
    private readonly ConcurrentQueue<BlockRange> _returned = new();
    private readonly long _blockSize;
    private readonly long _fileSize;
    private readonly long _totalBlocks;
    private int _drained;
    private long _next = -1;

    public BlockAllocator(long fileSize, long blockSize)
    {
        _fileSize = fileSize;
        _blockSize = Math.Max(1, blockSize);
        _totalBlocks = (_fileSize + _blockSize - 1) / _blockSize;
    }

    public long TotalBlocks => _totalBlocks;

    /// <summary>顺序块已全部分发，且没有待重发的区间。</summary>
    public bool NoMoreWork => Volatile.Read(ref _drained) != 0 && _returned.IsEmpty;

    public bool TryTake(out BlockRange range)
    {
        if (_returned.TryDequeue(out range)) return true;

        while (true)
        {
            var index = Interlocked.Increment(ref _next);
            if (index >= _totalBlocks)
            {
                Volatile.Write(ref _drained, 1);
                range = default;
                return false;
            }

            var start = index * _blockSize;
            var end = Math.Min(start + _blockSize, _fileSize) - 1;
            if (end < start) continue;

            range = new BlockRange(start, end);
            return true;
        }
    }

    /// <summary>把未完成的区间还回队列（摘除停滞连接、让出尾部时使用）。</summary>
    public void Return(BlockRange range)
    {
        if (!range.IsEmpty) _returned.Enqueue(range);
    }
}
