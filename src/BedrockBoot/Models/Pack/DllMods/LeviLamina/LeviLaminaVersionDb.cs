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
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina;

public class LeviLaminaVersionDb
{
    [JsonPropertyName("format_version")] public int FormatVersion { get; set; }

    [JsonPropertyName("versions")] public Dictionary<string, List<string>> Versions { get; set; } = new();

    internal static readonly string CacheFilePath = Path.Combine(PathsList.TempPath, "levilamina_version_cache.json");
    private static readonly TimeSpan CacheMaxAge = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly IComparer<string> VersionComparer = Comparer<string>.Create(CompareVersions);
    private static readonly object CacheGate = new();
    private static LeviLaminaVersionDb? _cache;
    private static DateTime _cacheTime;
    private static DateTime _retryAfter;
    private static int _cacheGeneration;
    private static Task<LeviLaminaVersionDb?>? _pendingRefresh;

    public static Task<LeviLaminaVersionDb?> FetchAsync(bool forceRefresh = false)
    {
        lock (CacheGate)
        {
            if (_pendingRefresh is { IsCompleted: false }) return _pendingRefresh;
            if (!forceRefresh && CanReuseCache()) return Task.FromResult(_cache);

            // A cold start may need disk I/O. Keep it off the caller's UI thread.
            var generation = _cacheGeneration;
            return Task.Run(() => LoadOrRefresh(forceRefresh, generation));
        }
    }

    private static bool CanReuseCache()
    {
        var now = DateTime.UtcNow;
        return now < _retryAfter || (_cache != null && _cacheTime <= now && now - _cacheTime < CacheMaxAge);
    }

    private static Task<LeviLaminaVersionDb?> LoadOrRefresh(bool forceRefresh, int generation)
    {
        lock (CacheGate)
        {
            if (generation != _cacheGeneration) return Task.FromResult(_cache);
            if (_pendingRefresh is { IsCompleted: false }) return _pendingRefresh;
            if (_cache == null && DateTime.UtcNow >= _retryAfter &&
                CacheFiles.Describe(PathsList.TempPath, CacheFilePath) is { } file)
            {
                try
                {
                    // Retain the original timestamp so a failed refresh never renews stale data.
                    _cache = ReadDatabase(file.Path);
                    _cacheTime = file.LastWriteUtc;
                }
                catch (Exception ex) when (ex is JsonException || CacheFiles.IsFileError(ex))
                {
                    Console.WriteLine($"[LeviLamina] Cannot read version cache: {ex.Message}");
                }
            }

            if (!forceRefresh && CanReuseCache()) return Task.FromResult(_cache);
            return _pendingRefresh = RefreshAsync(generation);
        }
    }

    private static LeviLaminaVersionDb ReadDatabase(string path)
    {
        using var stream = File.OpenRead(path);
        var result = JsonSerializer.Deserialize<LeviLaminaVersionDb>(stream, JsonOptions);
        if (result?.Versions is not { Count: > 0 } versions ||
            versions.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null ||
                                 pair.Value.Any(string.IsNullOrWhiteSpace)) ||
            !versions.Values.Any(list => list.Count > 0))
            throw new JsonException("Invalid or empty LeviLamina version list.");
        return result;
    }

    private static async Task<LeviLaminaVersionDb?> RefreshAsync(int generation)
    {
        string? tempFile = null;
        try
        {
            tempFile = Path.Combine(PathsList.TempPath, $"levilamina-versiondb-{Guid.NewGuid():N}.json");
            var downloader = new GithubFilesDownloader();
            if (!await downloader.DownloadAsync(
                    "https://github.com/LiteLDev/levilamina-client-version-db/raw/main/v2/version-db.json",
                    tempFile))
                throw new IOException("Version download did not complete.");

            var result = ReadDatabase(tempFile);
            lock (CacheGate)
            {
                // An in-flight request must not repopulate a cache the user just cleared.
                if (generation != _cacheGeneration) return result;
                _retryAfter = DateTime.MinValue;
                _cache = result;
                _cacheTime = DateTime.UtcNow;
                try
                {
                    CacheFiles.EnsurePlainDirectory(PathsList.TempPath);
                    if (CacheFiles.IsKnownMissing(CacheFilePath) ||
                        CacheFiles.Describe(PathsList.TempPath, CacheFilePath) != null)
                        CacheFiles.WriteAtomically(CacheFilePath, JsonSerializer.SerializeToUtf8Bytes(result));
                }
                catch (Exception ex) when (CacheFiles.IsFileError(ex))
                {
                    Console.WriteLine($"[LeviLamina] Cannot save version cache: {ex.Message}");
                }
            }
            return result;
        }
        catch (Exception ex)
        {
            lock (CacheGate)
            {
                if (generation != _cacheGeneration) return null;
                _retryAfter = DateTime.UtcNow.AddMinutes(1);
                Console.WriteLine($"[LeviLamina] Version refresh failed, cached={_cache != null}: {ex.Message}");
                return _cache;
            }
        }
        finally
        {
            try { if (tempFile != null) File.Delete(tempFile); }
            catch (Exception ex) when (CacheFiles.IsFileError(ex))
            {
                Console.WriteLine($"[LeviLamina] Cannot remove temporary download: {ex.Message}");
            }
        }
    }

    public static LeviLaminaVersionDb? Fetch(bool forceRefresh = false) =>
        FetchAsync(forceRefresh).GetAwaiter().GetResult();

    public static void ClearCache()
    {
        lock (CacheGate)
        {
            if (CacheFiles.Describe(PathsList.TempPath, CacheFilePath) is { } file)
                CacheFiles.TryDelete(file);
            ResetMemory();
        }
    }

    internal static void ClearPreviewed(Func<bool> clearDisk)
    {
        lock (CacheGate)
        {
            if (clearDisk()) ResetMemory();
        }
    }

    private static void ResetMemory()
    {
        _cache = null;
        _cacheTime = DateTime.MinValue;
        _retryAfter = DateTime.MinValue;
        _pendingRefresh = null;
        _cacheGeneration++;
    }

    public List<string> GetLeviLaminaVersions(string? bedrockVersion)
    {
        if (Versions == null || string.IsNullOrEmpty(bedrockVersion))
            return new List<string>();

        var normalized = bedrockVersion.Replace(".", "");

        foreach (var pair in Versions)
        {
            if (pair.Key.Replace(".", "") == normalized)
                return pair.Value.OrderDescending(VersionComparer).ToList();
        }

        return new List<string>();
    }

    public string? GetLatestLeviLaminaVersion(string bedrockVersion)
    {
        return GetLeviLaminaVersions(bedrockVersion).FirstOrDefault();
    }

    internal static int CompareVersions(string a, string b)
    {
        var (coreA, preA) = SplitPrerelease(a);
        var (coreB, preB) = SplitPrerelease(b);

        var segA = ParseCoreSegments(coreA);
        var segB = ParseCoreSegments(coreB);

        for (var i = 0; i < Math.Max(segA.Count, segB.Count); i++)
        {
            var x = i < segA.Count ? segA[i] : 0;
            var y = i < segB.Count ? segB[i] : 0;
            if (x != y) return x.CompareTo(y);
        }

        if (preA.Length == 0 || preB.Length == 0)
            return (preA.Length == 0).CompareTo(preB.Length == 0);

        var identifiersA = preA.Split('.');
        var identifiersB = preB.Split('.');
        for (var i = 0; i < Math.Min(identifiersA.Length, identifiersB.Length); i++)
        {
            var aPart = identifiersA[i];
            var bPart = identifiersB[i];
            var aNumeric = aPart.All(char.IsAsciiDigit);
            var bNumeric = bPart.All(char.IsAsciiDigit);
            if (aNumeric != bNumeric) return aNumeric ? -1 : 1;
            if (aNumeric && aPart.Length != bPart.Length) return aPart.Length.CompareTo(bPart.Length);

            var comparison = string.CompareOrdinal(aPart, bPart);
            if (comparison != 0) return comparison;
        }

        return identifiersA.Length.CompareTo(identifiersB.Length);
    }

    private static (string Core, string Pre) SplitPrerelease(string version)
    {
        version = version.Trim().TrimStart('v', 'V');
        var plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        var dash = version.IndexOf('-');
        return dash < 0 ? (version, string.Empty) : (version[..dash], version[(dash + 1)..]);
    }

    private static List<int> ParseCoreSegments(string core)
    {
        var segments = new List<int>();
        foreach (var part in core.Split('.'))
            segments.Add(int.TryParse(part, out var value) ? value : 0);
        return segments;
    }

    public bool IsVersionCompatible(string bedrockVersion, string leviLaminaVersion)
    {
        var versions = GetLeviLaminaVersions(bedrockVersion);
        return versions.Contains(leviLaminaVersion);
    }
}