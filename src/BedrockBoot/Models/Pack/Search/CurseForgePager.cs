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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack.CurseForge;
using Batch = BedrockBoot.Models.Pack.Search.CurseForgeSearchCache.Batch;

namespace BedrockBoot.Models.Pack.Search;

internal sealed class CurseForgePager(Func<CurseForgePager.Query, int, int, Task<CurseForgeResponse>> fetch,
    CurseForgeSearchCache cache)
{
    internal const int PageSize = 25;
    private const int BatchSize = 50;
    private const int MaxBatches = 5;

    internal sealed record Query(string Keyword, int? ClassId, int? CategoryId, int SourceIndex);

    private readonly object _gate = new();
    private readonly Dictionary<int, Task<Batch>> _batches = new();
    private Query? _query;
    private int _size;
    private int _generation;

    internal async Task<(List<CurseForgeResponse.ModData> Items, int Total)> GetPageAsync(
        Query query, int page, int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        var offset = checked((page - 1) * pageSize);
        // Keep other ISearch callers aligned even if their page size does not divide 50.
        var size = pageSize == PageSize ? BatchSize : pageSize;
        var start = offset - offset % size;
        Task<Batch> request;
        lock (_gate)
        {
            var generation = cache.Generation;
            if (query != _query || size != _size || _generation != generation)
            {
                _batches.Clear();
                _query = query;
                _size = size;
                _generation = generation;
            }
            request = GetBatch(query, start, size);
        }

        var result = (await request.ConfigureAwait(false)).Response;
        var total = result.Pagination?.TotalCount ?? start + result.Data.Count;
        var next = start + size;
        if (pageSize == PageSize && next < total)
        {
            lock (_gate)
            {
                // A refresh or a different query may have replaced this batch while it was loading.
                if (_generation == cache.Generation && _batches.GetValueOrDefault(start) == request &&
                    (!_batches.TryGetValue(next, out var upcoming) ||
                     upcoming.IsCompletedSuccessfully && !upcoming.Result.IsFresh(DateTime.UtcNow)))
                    _ = ObservePrefetchAsync(GetBatch(query, next, size), next);
            }
        }

        return (result.Data.Skip(offset - start).Take(pageSize).ToList(), total);
    }

    private Task<Batch> GetBatch(Query query, int start, int size)
    {
        if (_batches.TryGetValue(start, out var task) &&
            (!task.IsCompleted || task.IsCompletedSuccessfully && task.Result.IsFresh(DateTime.UtcNow)))
            return task;

        if (_batches.Count >= MaxBatches && !_batches.ContainsKey(start))
            _batches.Remove(_batches.Keys.MaxBy(index => Math.Abs(index - start)));

        var generation = _generation;
        return _batches[start] = Task.Run(() => FetchAsync(query, start, size, generation));
    }

    private async Task<Batch> FetchAsync(Query query, int start, int size, int generation)
    {
        var path = cache.FileName(query, start, size);
        if (cache.Read(path) is { } hit) return hit;

        var response = await fetch(query, start, size).ConfigureAwait(false);
        if (response?.Data == null) throw new InvalidOperationException("CurseForge 返回了无效的资源列表");
        var batch = new Batch(response, DateTime.UtcNow);
        cache.Save(path, batch, generation);
        return batch;
    }

    private static async Task ObservePrefetchAsync(Task<Batch> request, int start)
    {
        try
        {
            await request.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CurseForge] 预取失败，index={start}，翻页时重试：{ex.Message}");
        }
    }
}
