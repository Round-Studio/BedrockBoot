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
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina;

public class LeviLaminaVersionDb
{
    [JsonPropertyName("format_version")] public int FormatVersion { get; set; }

    [JsonPropertyName("versions")] public Dictionary<string, List<string>> Versions { get; set; }

    private static LeviLaminaVersionDb _cache;
    private static DateTime _cacheTime;
    private static readonly TimeSpan _cacheDuration = TimeSpan.FromMinutes(30);
    private static readonly object _lock = new object();
    private static readonly IComparer<string> VersionComparer = Comparer<string>.Create(CompareVersions);

    private static Task<LeviLaminaVersionDb>? _pendingRefresh;
    private static DateTime _retryAfter;

    public static Task<LeviLaminaVersionDb> FetchAsync(bool forceRefresh = false)
    {
        lock (_lock)
        {
            if (_pendingRefresh is { IsCompleted: false }) return _pendingRefresh;

            var now = DateTime.UtcNow;
            if (!forceRefresh && ((_cache != null && now - _cacheTime < _cacheDuration) || now < _retryAfter))
                return Task.FromResult(_cache);

            return _pendingRefresh = Task.Run(RefreshAsync);
        }
    }

    private static async Task<LeviLaminaVersionDb> RefreshAsync()
    {
        try
        {
            string tempFile = Path.Combine(PathsList.TempPath, $"levilamina-versiondb-{Guid.NewGuid():N}.json");
            var downloader = new GithubFilesDownloader();
            await downloader.DownloadAsync(
                "https://github.com/LiteLDev/levilamina-client-version-db/raw/main/v2/version-db.json",
                tempFile, null, CancellationToken.None);

            string json = await File.ReadAllTextAsync(tempFile);
            try
            {
                File.Delete(tempFile);
            }
            catch
            {
            }

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };
            var result = JsonSerializer.Deserialize<LeviLaminaVersionDb>(json, options);

            lock (_lock)
            {
                if (result?.Versions == null) throw new JsonException("Missing versions");
                _retryAfter = DateTime.MinValue;
                _cache = result;
                _cacheTime = DateTime.UtcNow;
            }

            return result;
        }
        catch
        {
            lock (_lock)
            {
                _retryAfter = DateTime.UtcNow.AddMinutes(1);
                return _cache;
            }
        }
    }

    public static LeviLaminaVersionDb Fetch(bool forceRefresh = false)
    {
        return FetchAsync(forceRefresh).GetAwaiter().GetResult();
    }

    public static void ClearCache()
    {
        lock (_lock)
        {
            _cache = null;
            _cacheTime = DateTime.MinValue;
            _retryAfter = DateTime.MinValue;
        }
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