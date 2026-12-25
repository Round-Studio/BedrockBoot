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

    public bool CanSplit(long minBytes)
    {
        lock (_gate)
        {
            return _blocks.Any(block => !block.Dropped && block.Remaining >= 2 * minBytes);
        }
    }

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
    ///     在登记表锁内选定并切分区间，保证 Remove 返回时所有针对该块的切分都已结束。
    ///     如果候选块正在写盘，本轮让过，避免持有登记表锁等待 I/O。
    /// </summary>
    public BlockRange? TrySteal(int selfWorkerId, long minStealBytes)
    {
        lock (_gate)
        {
            InflightBlock? victim = null;
            long best = minStealBytes * 2 - 1;
            foreach (var block in _blocks)
            {
                if (block.WorkerId == selfWorkerId || block.Dropped) continue;
                var remaining = block.Remaining;
                if (remaining <= best) continue;
                best = remaining;
                victim = block;
            }
            if (victim is null || !victim.Gate.Wait(0)) return null;
            try
            {
                var remaining = victim.Remaining;
                if (remaining < minStealBytes * 2) return null;

                var midpoint = victim.Cursor + remaining / 2;
                var end = victim.ShrinkTo(midpoint - 1);
                return new BlockRange(midpoint, end);
            }
            finally
            {
                victim.Gate.Release();
            }
        }
    }
}
