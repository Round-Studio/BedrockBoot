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
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;

namespace BedrockBoot.Models.Translate;

internal sealed class McimSummaryCache(string? filePath = null, TimeProvider? clock = null)
{
    internal static readonly string CacheFilePath = Path.Combine(PathsList.TempPath, "mcim_summaries.json");
    internal static readonly McimSummaryCache Shared = new(CacheFilePath);
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(VersionHelper.CacheLifetimeHours);
    private readonly object _gate = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private Dictionary<int, Entry>? _entries;
    private Task? _save;
    private readonly Dictionary<int, (string Original, Task<string?> Result)> _pending = new();

    private sealed record Entry(string Original, string Text, DateTimeOffset SavedAt)
    {
        [JsonIgnore] public Task<string?> Result { get; set; } = Task.FromResult<string?>(Text);
        public bool IsFresh(DateTimeOffset now) =>
            !string.IsNullOrWhiteSpace(Text) && SavedAt <= now && now - SavedAt <= Lifetime;
    }

    // Reserve misses before issuing requests so search and recommendation cards share the same work.
    internal Task<string?> GetOrAdd(int id, string original, Func<Task<string?>> fetch)
    {
        lock (_gate)
        {
            _entries ??= Load();
            if (_entries.TryGetValue(id, out var entry) && entry.Original == original && entry.IsFresh(_clock.GetUtcNow()))
                return entry.Result;
            if (_pending.TryGetValue(id, out var running) && running.Original == original) return running.Result;

            var source = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = (original, source.Task);
            _ = PopulateAsync(id, original, source, fetch);
            return source.Task;
        }
    }

    private async Task PopulateAsync(int id, string original, TaskCompletionSource<string?> source,
        Func<Task<string?>> fetch)
    {
        try
        {
            var text = await fetch().ConfigureAwait(false);
            Task? save = null;
            lock (_gate)
            {
                if (_pending.TryGetValue(id, out var current) && current.Result == source.Task)
                {
                    _pending.Remove(id);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        _entries![id] = new Entry(original, text, _clock.GetUtcNow()) { Result = source.Task };
                        if (filePath != null) save = _save ??= SaveAsync();
                    }
                }
            }
            if (save != null) await save.ConfigureAwait(false);
            source.SetResult(text);
        }
        catch (Exception ex)
        {
            lock (_gate)
                if (_pending.TryGetValue(id, out var current) && current.Result == source.Task)
                    _pending.Remove(id);
            source.SetException(ex);
        }
    }

    internal void ClearPreviewed(Action clearDisk)
    {
        lock (_gate)
        {
            clearDisk();
            _entries = null;
            _pending.Clear();
        }
    }

    private Dictionary<int, Entry> Load()
    {
        try
        {
            if (filePath != null && CacheFiles.Describe(Path.GetDirectoryName(filePath)!, filePath) != null)
            {
                var entries = JsonSerializer.Deserialize<Dictionary<int, Entry>>(File.ReadAllBytes(filePath));
                var now = _clock.GetUtcNow();
                return entries?.Where(pair => pair.Value?.IsFresh(now) == true).ToDictionary() ?? [];
            }
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex) || ex is JsonException)
        {
            Console.WriteLine($"[MCIM] 读取简介缓存失败：{ex.Message}");
        }
        return [];
    }

    // Coalesce responses arriving together into one atomic write.
    private async Task SaveAsync()
    {
        await Task.Delay(30).ConfigureAwait(false);
        lock (_gate)
        {
            _save = null;
            if (_entries != null) Save(_entries);
        }
    }

    private void Save(Dictionary<int, Entry> entries)
    {
        if (filePath == null) return;
        try
        {
            var now = _clock.GetUtcNow();
            foreach (var id in entries.Where(p => !p.Value.IsFresh(now)).Select(p => p.Key).ToArray())
                entries.Remove(id);
            CacheFiles.WriteAtomically(filePath, JsonSerializer.SerializeToUtf8Bytes(entries));
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex) || ex is JsonException)
        {
            Console.WriteLine($"[MCIM] 保存简介缓存失败：{ex.Message}");
        }
    }
}
