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
using System.Threading;
using BedrockBoot.Standard.Entity.Game;
using System.Diagnostics;

namespace BedrockBoot.Core.Models.Helper;

public static class InstalledGameStorage
{
    private enum Category { Game, Worlds, Backups, Resources, Mods, Shaders, Screenshots, Capes, SharedAssets, UnusedAssets }
    public sealed record Entry(string Name, string Version, string BuildType, string Path,
        long GameBytes, long WorldBytes, long BackupBytes, long ResourceBytes, bool IncludesShared, bool Incomplete)
    {
        public VersionConfig.VersionInfo? IconInfo { get; init; }
        public Dictionary<string,long> SharedFolders { get; init; } = new();
        public long ModBytes { get; init; }
        public long ShaderBytes { get; init; }
        public bool ArkeEnabled { get; init; }
        public long CapeBytes { get; init; }
        public long ScreenshotBytes { get; init; }
        public DateTime? InstalledUtc { get; init; }
        public DateTime? LastPlayed { get; init; }
        public long? PlayedSeconds { get; init; }
        public long Bytes => GameBytes + WorldBytes + BackupBytes + ResourceBytes + ModBytes + ShaderBytes + ScreenshotBytes + CapeBytes;
    }
    public sealed record Overview(long GameBytes, long WorldBytes, long BackupBytes, long ResourceBytes,
        long ModBytes, long ShaderBytes, long ScreenshotBytes, long CapeBytes, long SharedAssetBytes = 0, long UnusedAssetBytes = 0)
    {
        public long Bytes => GameBytes + WorldBytes + BackupBytes + ResourceBytes + ModBytes + ShaderBytes + ScreenshotBytes + CapeBytes + SharedAssetBytes + UnusedAssetBytes;
    }

    public sealed record Report(IReadOnlyList<Entry> Instances, int UnavailableFolders, Overview Total)
    {
        public SharedAssetStorage.Preview? Assets { get; init; }
        public BackupScanIssues BackupIssues { get; init; }
    }

    public static Report Scan(IReadOnlyList<string> gameFolders, CancellationToken cancellationToken = default,
        string? backupRoot = null, Func<VersionConfig, IEnumerable<string>>? externalFolders = null, Action<long>? reportBytes = null,
        string? onlyInstance = null, Action<Overview>? reportUsage = null, bool scanSharedAssets = true)
    {
        var entries = new Dictionary<string, Entry>(CacheFiles.PathComparer);
        var shared = new Dictionary<string, (long Bytes, bool Incomplete)>(CacheFiles.PathComparer);
        var visited = new HashSet<string>(CacheFiles.PathComparer);
        var unavailable = 0;
        var unique = new long[Enum.GetValues<Category>().Length];
        long bytesRead = 0;
        SharedAssetStorage.Preview? assets = null;
        var clock = Stopwatch.StartNew();
        Overview Current() => new(unique[(int)Category.Game], unique[(int)Category.Worlds], unique[(int)Category.Backups],
            unique[(int)Category.Resources], unique[(int)Category.Mods], unique[(int)Category.Shaders],
            unique[(int)Category.Screenshots], unique[(int)Category.Capes], unique[(int)Category.SharedAssets],
            unique[(int)Category.UnusedAssets]);
        void CountFile(Category category, long bytes)
        {
            unique[(int)category] += bytes;
            bytesRead += bytes;
            reportBytes?.Invoke(bytesRead);
            if (reportUsage != null && clock.ElapsedMilliseconds >= 35)
            {
                reportUsage(Current());
                clock.Restart();
            }
        }
        foreach (var folder in gameFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder)) continue;

            try
            {
                var versionsPath = Path.TrimEndingDirectorySeparator(GameInfoHelper.GetVersionsPath(folder));
                if (onlyInstance != null && !CacheFiles.PathComparer.Equals(versionsPath, Path.GetDirectoryName(onlyInstance))) continue;
                if (!visited.Add(versionsPath)) continue;
                // The object store belongs to the root, even after its last instance is removed.
                if (scanSharedAssets)
                {
                    var library = SharedAssetStorage.Scan(folder, cancellationToken);
                    if (gameFolders.Count == 1) assets = library;
                    var unused = library.UnusedBytes;
                    CountFile(Category.SharedAssets, library.TotalBytes - unused);
                    CountFile(Category.UnusedAssets, unused);
                    if (library.Incomplete) unavailable++;
                }
                if (!CacheFiles.IsPlainDirectory(versionsPath, out var reason))
                {
                    if (!CacheFiles.IsKnownMissing(versionsPath))
                    {
                        LogSkipped(versionsPath, reason);
                        unavailable++;
                    }
                    continue;
                }

                foreach (var directory in onlyInstance == null ? Directory.EnumerateDirectories(versionsPath) : new[] { onlyInstance })
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (onlyInstance != null && CacheFiles.IsKnownMissing(directory)) continue;
                    if (!CacheFiles.IsPlainDirectory(directory, out reason))
                    {
                        LogSkipped(directory, reason);
                        unavailable++;
                        continue;
                    }

                    try
                    {
                        var config = GameInfoHelper.ReadInstalledStorageConfig(directory);
                        if (config == null) continue;

                        DateTime? installed = null;
                        try
                        {
                            var created = Directory.GetCreationTimeUtc(directory);
                            if (created > DateTime.FromFileTimeUtc(0)) installed = created;
                        }
                        catch (Exception ex) when (CacheFiles.IsFileError(ex)) { }

                        var usage = Measure(directory, Category.Game, cancellationToken, CountFile, out var incomplete);
                        var sharedFolders = new Dictionary<string,long>(CacheFiles.PathComparer);
                        var includesShared = false;
                        if (externalFolders != null)
                        {
                            try
                            {
                                foreach (var path in externalFolders(config).Distinct(CacheFiles.PathComparer))
                                {
                                    if (!CacheFiles.IsPlainDirectory(path, out var externalError))
                                    {
                                        if (!CacheFiles.IsKnownMissing(path)) LogSkipped(path, externalError);
                                        continue;
                                    }
                                    var category = ContentCategory(Path.GetFileName(path));
                                    if (category == Category.Game) continue;
                                    if (!shared.TryGetValue(path, out var size))
                                    {
                                        var measured = Measure(path, category, cancellationToken, CountFile, out var partial);
                                        size = (measured[(int)category], partial);
                                        shared.Add(path, size);
                                    }
                                    sharedFolders[path] = size.Bytes;
                                    usage[(int)category] += size.Bytes;
                                    includesShared |= size.Bytes > 0;
                                    incomplete |= size.Incomplete;
                                }
                            }
                            catch (Exception ex) when (CacheFiles.IsFileError(ex))
                            {
                                LogSkipped(directory, ex.Message);
                                incomplete = true;
                            }
                        }
                        var info = config.Info;
                        entries[directory] = new Entry(info.VersionName, info.Version, info.BuildType.ToString(),
                            directory, usage[(int)Category.Game], usage[(int)Category.Worlds], 0, usage[(int)Category.Resources],
                            includesShared, incomplete)
                        {
                            SharedFolders = sharedFolders,
                            ModBytes = usage[(int)Category.Mods],
                            ShaderBytes = usage[(int)Category.Shaders],
                            ArkeEnabled = File.Exists(Path.Combine(directory, "config", "BedrockBoot2", "levilamina", "ll.mods", "arke", "arke.dll")),
                            CapeBytes = usage[(int)Category.Capes],
                            ScreenshotBytes = usage[(int)Category.Screenshots],
                            IconInfo = config.Info,
                            InstalledUtc = installed,
                            PlayedSeconds = config.PlayerData?.TotalPlayTime is >= 0 ? config.PlayerData.TotalPlayTime : null,
                            LastPlayed = config.PlayerData?.LastPlayTime
                        };
                    }
                    catch (Exception ex) when (CacheFiles.IsFileError(ex))
                    {
                        LogSkipped(directory, ex.Message);
                        unavailable++;
                    }
                }
            }
            catch (Exception ex) when (CacheFiles.IsFileError(ex))
            {
                LogSkipped(folder, ex.Message);
                unavailable++;
            }
        }

        BackupScanIssues backupIssues = default;
        if (backupRoot != null && entries.Count > 0)
        {
            backupIssues = BackupDirectoryScanner.Scan(backupRoot, cancellationToken, (directory, owner) =>
            {
                if (!entries.TryGetValue(owner, out var entry)) return;
                var size = Measure(directory, Category.Backups, cancellationToken, CountFile, out var partial);
                entries[owner] = entry with { BackupBytes = entry.BackupBytes + size[(int)Category.Backups],
                    Incomplete = entry.Incomplete || partial };
            });
            unavailable += backupIssues.UnavailableFolders;
        }

        var total = Current();
        reportUsage?.Invoke(total);
        return new Report(entries.Values.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.Path, CacheFiles.PathComparer).ToArray(), unavailable, total)
        {
            Assets = assets,
            BackupIssues = backupIssues
        };
    }

    public static long FolderBytes(string root)
    {
        if (!CacheFiles.IsPlainDirectory(root)) return 0;
        return Measure(root, Category.Backups, CancellationToken.None, (_, _) => { }, out _)[(int)Category.Backups];
    }

    public static Report ReplaceInstance(Report previous, string path, Entry? replacement,
        SharedAssetStorage.Preview? assets = null, BackupScanIssues? backupIssues = null)
    {
        var entries = previous.Instances.Where(x => !CacheFiles.PathComparer.Equals(x.Path, path)).ToList();
        if (replacement != null) entries.Insert(0, replacement);
        var seen = new HashSet<string>(CacheFiles.PathComparer);
        long worlds = entries.Sum(x => x.WorldBytes), packs = entries.Sum(x => x.ResourceBytes), shots = entries.Sum(x => x.ScreenshotBytes);
        foreach (var entry in entries)
            foreach (var pair in entry.SharedFolders)
            {
                if (seen.Add(pair.Key)) continue;
                switch (ContentCategory(Path.GetFileName(pair.Key)))
                {
                    case Category.Worlds: worlds -= pair.Value; break;
                    case Category.Screenshots: shots -= pair.Value; break;
                    case Category.Resources: packs -= pair.Value; break;
                }
            }
        var issues = backupIssues ?? previous.BackupIssues;
        var updated = previous with
        {
            Instances = entries,
            BackupIssues = issues,
            UnavailableFolders = previous.UnavailableFolders - previous.BackupIssues.UnavailableFolders + issues.UnavailableFolders,
            Total = new Overview(entries.Sum(x => x.GameBytes), worlds, entries.Sum(x => x.BackupBytes), packs,
                entries.Sum(x => x.ModBytes), entries.Sum(x => x.ShaderBytes), shots, entries.Sum(x => x.CapeBytes),
                previous.Total.SharedAssetBytes, previous.Total.UnusedAssetBytes)
        };
        return assets == null ? updated : ReplaceAssets(updated, assets);
    }

    public static Report ReplaceAssets(Report previous, SharedAssetStorage.Preview assets)
    {
        var unused = assets.UnusedBytes;
        var unavailable = previous.UnavailableFolders - (previous.Assets?.Incomplete == true ? 1 : 0);
        return previous with
        {
            Assets = assets,
            UnavailableFolders = Math.Max(0, unavailable) + (assets.Incomplete ? 1 : 0),
            Total = previous.Total with { SharedAssetBytes = assets.TotalBytes - unused, UnusedAssetBytes = unused }
        };
    }

    private static void LogSkipped(string path, string? reason) =>
        Console.WriteLine($"[InstalledGameStorage] Skipped: {path} ({reason})");

    private static Category ChildCategory(DirectoryInfo child, Category parent, string root)
    {
        var comparer = CacheFiles.PathComparer;
        if (parent == Category.Mods && comparer.Equals(child.Name, "shaderpacks") &&
            comparer.Equals(child.Parent?.Name, "arke") &&
            comparer.Equals(child.Parent?.Parent?.Name, "ll.mods"))
            return Category.Shaders;
        if (parent != Category.Game) return parent;

        if (comparer.Equals(child.Name, "capes") && comparer.Equals(Path.GetRelativePath(root, child.FullName), Path.Combine("config", "BedrockBoot2", "capes")))
            return Category.Capes;
        if (comparer.Equals(child.Name, "mods") || comparer.Equals(child.Name, "ll.mods"))
        {
            var relative = Path.GetRelativePath(root, child.FullName);
            if (comparer.Equals(relative, "mods") || comparer.Equals(relative, Path.Combine("config", "BedrockBoot2", "mods")) ||
                comparer.Equals(relative, Path.Combine("config", "BedrockBoot2", "levilamina", "ll.mods")))
                return Category.Mods;
        }
        return comparer.Equals(child.Parent?.Name, "com.mojang") ? ContentCategory(child.Name) : Category.Game;
    }

    private static Category ContentCategory(string name)
    {
        var comparer = CacheFiles.PathComparer;
        if (comparer.Equals(name, "minecraftWorlds")) return Category.Worlds;
        if (comparer.Equals(name, "Screenshots")) return Category.Screenshots;
        if (comparer.Equals(name, "resource_packs") || comparer.Equals(name, "development_resource_packs") ||
            comparer.Equals(name, "behavior_packs") || comparer.Equals(name, "development_behavior_packs"))
            return Category.Resources;
        return Category.Game;
    }

    private static long[] Measure(string root, Category initialCategory, CancellationToken cancellationToken,
        Action<Category, long> countFile, out bool incomplete)
    {
        const FileAttributes excluded = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device;
        var pending = new Stack<(string Path, Category Category)>();
        pending.Push((root, initialCategory));
        var sizes = new long[(int)Category.UnusedAssets + 1];
        incomplete = false;
        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CacheFiles.IsPlainDirectory(current.Path, out var reason))
            {
                LogSkipped(current.Path, reason);
                incomplete = true;
                continue;
            }

            try
            {
                foreach (var item in new DirectoryInfo(current.Path).EnumerateFileSystemInfos())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var attributes = item.Attributes;
                        if ((attributes & excluded) != 0)
                        {
                            if (item is DirectoryInfo) LogSkipped(item.FullName, attributes.ToString());
                            continue;
                        }

                        if (item is DirectoryInfo child)
                            pending.Push((child.FullName, ChildCategory(child, current.Category, root)));
                        else if (item is FileInfo file)
                        {
                            var bytes = file.Length;
                            sizes[(int)current.Category] += bytes;
                            countFile(current.Category, bytes);
                        }
                    }
                    catch (Exception ex) when (CacheFiles.IsFileError(ex))
                    {
                        LogSkipped(item.FullName, ex.Message);
                        incomplete = true;
                    }
                }
            }
            catch (Exception ex) when (CacheFiles.IsFileError(ex))
            {
                LogSkipped(current.Path, ex.Message);
                incomplete = true;
            }
        }

        return sizes;
    }
}
