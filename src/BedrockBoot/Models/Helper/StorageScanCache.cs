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
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using Kind = BedrockBoot.Standard.Enum.Config.CacheCleanupCategories;

namespace BedrockBoot.Models.Helper;

// Only persist display data. Deletion candidates must come from a live preview.
internal static class StorageScanCache
{
    private static readonly string DirectoryPath = Path.Combine(PathsList.RootConfigPath, "BedrockBoot.Cache", "storage-v1");
    private static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true };
    private const int MaxSize = 16 * 1024 * 1024;

    internal sealed record Amount(long Bytes, int Count);
    internal sealed record Launcher(DateTimeOffset ScannedAt, Dictionary<Kind, Amount> Categories, int UnavailableFolders);
    internal sealed record Game(DateTimeOffset ScannedAt, string VersionsPath, InstalledGameStorage.Report Report, int UnusedCount, bool Modified = false);

    private static string FileName(string scope)
    {
        if (OperatingSystem.IsWindows()) scope = scope.ToUpperInvariant();
        return Path.Combine(DirectoryPath, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope))) + ".json");
    }

    internal static string LauncherKey(string[] roots) =>
        "launcher\0" + string.Join("\0", roots.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(CacheFiles.PathComparer)
            .Order(CacheFiles.PathComparer));

    internal static Task<Launcher?> LoadLauncherAsync(string key) => LoadAsync<Launcher>(key, data =>
        data.ScannedAt != default && data.UnavailableFolders >= 0 && data.Categories is { Count: 5 } &&
        new[] { Kind.Images, Kind.Versions, Kind.Translations, Kind.CurseForgeSearch, Kind.GamePackages }.All(k =>
            data.Categories.TryGetValue(k, out var value) && value is { Bytes: >= 0 and <= long.MaxValue / 5, Count: >= 0 and <= int.MaxValue / 5 }));

    internal static Task<Game?> LoadGameAsync(string versionsPath) => LoadAsync<Game>(versionsPath, data =>
    {
        if (data.ScannedAt == default || !CacheFiles.PathComparer.Equals(versionsPath, data.VersionsPath) ||
            data.Report is not { Total: not null, Instances: not null, Assets: { Unused.Count: 0 } assets } ||
            !CacheFiles.PathComparer.Equals(assets.Root, Path.GetDirectoryName(versionsPath)) || data.UnusedCount < 0 ||
            (data.UnusedCount > 0 && (assets.ReferencesUnknown || assets.Incomplete))) return false;

        var issues = data.Report.BackupIssues;
        if (issues is { MissingManifests: < 0 } or { InvalidManifests: < 0 } or { UnavailableFolders: < 0 } ||
            issues.UnavailableFolders > data.Report.UnavailableFolders) return false;

        var total = data.Report.Total;
        if (total.GameBytes < 0 || total.WorldBytes < 0 || total.BackupBytes < 0 || total.ResourceBytes < 0 ||
            total.ModBytes < 0 || total.ShaderBytes < 0 || total.CapeBytes < 0 || total.ScreenshotBytes < 0 ||
            total.SharedAssetBytes < 0 || total.UnusedAssetBytes < 0 || total.Bytes < 0 ||
            assets.TotalBytes != total.SharedAssetBytes + total.UnusedAssetBytes) return false;

        var seen = new HashSet<string>(CacheFiles.PathComparer);
        return data.Report.Instances.All(entry => entry is { Name: not null, Version: not null, SharedFolders: not null } &&
            entry.GameBytes >= 0 && entry.WorldBytes >= 0 && entry.BackupBytes >= 0 && entry.ResourceBytes >= 0 &&
            entry.ModBytes >= 0 && entry.ShaderBytes >= 0 && entry.CapeBytes >= 0 && entry.ScreenshotBytes >= 0 &&
            IsInstancePath(versionsPath, entry.Path) && seen.Add(entry.Path));
    });

    internal static bool IsInstancePath(string versionsPath, string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        CacheFiles.PathComparer.Equals(path, Path.GetFullPath(path)) &&
        CacheFiles.PathComparer.Equals(versionsPath, Path.GetDirectoryName(path)) &&
        !string.IsNullOrEmpty(Path.GetFileName(path));

    internal static Task<bool> SaveGameAsync(DateTimeOffset scannedAt, string versionsPath, InstalledGameStorage.Report report, int? cachedCount = null, bool modified = false)
    {
        if (report.Assets is not { } assets) return Task.FromResult(false);
        var summary = report with { Assets = assets with { Unused = [] } };
        return SaveAsync(versionsPath, new Game(scannedAt, versionsPath, summary, cachedCount ?? assets.Unused.Count, modified));
    }

    private static Task<T?> LoadAsync<T>(string key, Func<T, bool> isValid) where T : class => Task.Run(() =>
    {
        var path = FileName(key);
        try
        {
            if (CacheFiles.Describe(DirectoryPath, path) is not { Bytes: > 0 and <= MaxSize }) return null;
            var data = JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Options);
            if (data != null && isValid(data)) return data;
            Console.WriteLine($"[StorageScanCache] Invalid snapshot {path}");
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex) || ex is JsonException or OverflowException)
        {
            Console.WriteLine($"[StorageScanCache] Cannot read {path} ({ex.Message})");
        }
        return null;
    });

    internal static Task<bool> SaveAsync<T>(string key, T data) => Task.Run(() =>
    {
        var path = FileName(key);
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Options);
            if (bytes.Length > MaxSize) throw new IOException("Storage snapshot too large.");
            CacheFiles.WriteAtomically(path, bytes);
            return true;
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex) || ex is JsonException)
        {
            Console.WriteLine($"[StorageScanCache] Cannot save {path} ({ex.Message})");
            return false;
        }
    });
}
