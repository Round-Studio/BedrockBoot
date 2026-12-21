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

/// <summary>仅保留起步区间和被摘除连接归还的区间。后续连接从在途区间拆分。</summary>
internal sealed class BlockAllocator
{
    private readonly ConcurrentQueue<BlockRange> _pending = new();

    public BlockAllocator(long fileSize, int initialConnections)
    {
        var length = fileSize / initialConnections;
        var extra = fileSize % initialConnections;
        long start = 0;
        for (var i = 0; i < initialConnections && start < fileSize; i++)
        {
            var next = start + length + (i < extra ? 1 : 0);
            _pending.Enqueue(new BlockRange(start, next - 1));
            start = next;
        }
    }

    public bool IsEmpty => _pending.IsEmpty;

    public bool TryTake(out BlockRange range) => _pending.TryDequeue(out range);

    public void Return(BlockRange range)
    {
        if (!range.IsEmpty) _pending.Enqueue(range);
    }
}
