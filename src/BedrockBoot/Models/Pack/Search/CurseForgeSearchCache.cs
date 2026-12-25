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
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack.CurseForge;

namespace BedrockBoot.Models.Pack.Search;

internal sealed class CurseForgeSearchCache(string directory)
{
    internal static readonly CurseForgeSearchCache Shared = new(Path.Combine(PathsList.TempPath, "CurseForgeSearch"));
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(VersionHelper.CacheLifetimeHours);
    private readonly object _gate = new();
    private const int MaxFiles = 128;
    private int _generation;
    internal int Generation => Volatile.Read(ref _generation);

    internal sealed record Batch(CurseForgeResponse Response, DateTime SavedUtc)
    {
        internal bool IsFresh(DateTime now) => SavedUtc <= now && now - SavedUtc <= Lifetime;
    }

    internal string FileName(CurseForgePager.Query query, int start, int size)
    {
        var key = JsonSerializer.SerializeToUtf8Bytes(new { query, start, size });
        return Path.Combine(directory, Convert.ToHexString(SHA256.HashData(key)) + ".json");
    }

    internal IReadOnlyList<CacheFiles.Entry> Preview() => CacheFiles.Enumerate(directory,
        name => name.Length == 69 && name.EndsWith(".json", StringComparison.Ordinal)
                                  && name.Take(64).All(Uri.IsHexDigit));

    internal void ClearPreviewed(Action clear)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
            clear();
        }
    }

    internal Batch? Read(string path)
    {
        try
        {
            var file = CacheFiles.Describe(directory, path);
            if (file == null || DateTime.UtcNow - file.LastWriteUtc > Lifetime || file.LastWriteUtc > DateTime.UtcNow)
                return null;
            var response = JsonSerializer.Deserialize<CurseForgeResponse>(File.ReadAllBytes(path));
            if (response?.Data != null && response.Data.All(mod => mod != null))
                return new Batch(response, file.LastWriteUtc);
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex) || ex is JsonException)
        {
            Console.WriteLine($"[CurseForge] 读取搜索缓存失败：{ex.Message}");
        }
        return null;
    }

    internal void Save(string path, Batch batch, int generation)
    {
        try
        {
            lock (_gate)
            {
                if (generation != _generation) return;
                CacheFiles.WriteAtomically(path, JsonSerializer.SerializeToUtf8Bytes(batch.Response));
                var now = DateTime.UtcNow;
                var files = Preview().OrderByDescending(f => f.LastWriteUtc);
                foreach (var file in files.Where((f, i) => i >= MaxFiles || now - f.LastWriteUtc > Lifetime))
                    CacheFiles.TryDelete(file);
            }
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex) || ex is JsonException)
        {
            Console.WriteLine($"[CurseForge] 保存搜索缓存失败：{ex.Message}");
        }
    }
}
