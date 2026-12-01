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
///     在途区间登记表，负责"尾部窃取"：队列耗尽后，空闲连接从剩余量最大的在途区间里切走后半段。
/// </summary>
internal sealed class InflightRegistry
{
    private readonly object _gate = new();
    private readonly List<InflightBlock> _blocks = new();

    public void Add(InflightBlock block)
    {
        lock (_gate)
        {
            _blocks.Add(block);
        }
    }

    public void Remove(InflightBlock block)
    {
        lock (_gate)
        {
            _blocks.Remove(block);
        }
    }

    /// <summary>
    ///     尝试从别的连接手里切走后半段。为了不阻塞正常读写，先挑候选再加锁，
    ///     真正切分在候选区间的 Gate 内完成，保证不会与对方的写入交叉。
    /// </summary>
    public async Task<BlockRange?> TryStealAsync(int selfWorkerId, long minStealBytes,
        CancellationToken cancellationToken)
    {
        InflightBlock? victim = null;
        long best = minStealBytes * 2 - 1;
        lock (_gate)
        {
            foreach (var block in _blocks)
            {
                if (block.WorkerId == selfWorkerId) continue;
                var remaining = block.Remaining;
                if (remaining <= best) continue;
                best = remaining;
                victim = block;
            }
        }

        if (victim is null) return null;

        await victim.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cursor = victim.Cursor;
            var end = victim.End;
            var remaining = end - cursor + 1;

            // 候选可能在等待期间已经完工或已被别人切走
            if (remaining < minStealBytes * 2) return null;

            var midpoint = cursor + remaining / 2;
            victim.ShrinkTo(midpoint - 1);
            return new BlockRange(midpoint, end);
        }
        finally
        {
            victim.Gate.Release();
        }
    }
}
