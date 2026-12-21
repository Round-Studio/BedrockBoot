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
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Translate;
using BedrockBoot.Models.Pack.Search;

using Kind = BedrockBoot.Standard.Enum.Config.CacheCleanupCategories;

namespace BedrockBoot.Models.Helper;

internal static class CacheManagement
{
    internal static readonly int[] AutoCleanupAges = [0, 7, 14, 30, 90];

    internal sealed record Preview(
        IReadOnlyDictionary<Kind, IReadOnlyList<CacheFiles.Entry>> Files, int UnavailableFolders);

    internal sealed record Result(int RemovedFiles, long RemovedBytes, int SkippedFiles, bool PackagesBusy,
        bool IndexUpdated);

    internal static Preview Scan(IReadOnlyList<string> roots)
    {
        var packages = new List<CacheFiles.Entry>();
        var directories = ResolvePackageDirectories(roots, out var unavailable);
        foreach (var directory in directories)
        {
            packages.AddRange(CacheFiles.Enumerate(directory,
                name => string.Equals(Path.GetExtension(name), ".insPack", StringComparison.OrdinalIgnoreCase))
                .Where(x => x.Bytes != 0));
        }

        var files = ScanOrdinaryCaches();
        files[Kind.GamePackages] = packages;
        return new Preview(files, unavailable);
    }

    internal static bool ClearExpired(int days, DateTime utcNow, Kind categories, IReadOnlyList<string> roots)
    {
        if (days <= 0 || !AutoCleanupAges.Contains(days) || categories == Kind.None) return false;

        var cutoff = utcNow.AddDays(-days);
        var files = categories.HasFlag(Kind.GamePackages) ? Scan(roots).Files : ScanOrdinaryCaches();
        var expired = files.Where(item => categories.HasFlag(item.Key))
            .ToDictionary(item => item.Key, item => (IReadOnlyList<CacheFiles.Entry>)
                item.Value.Where(file => file.LastWriteUtc <= cutoff).ToArray());
        var selected = expired.Where(item => item.Value.Count > 0).Select(item => item.Key).ToHashSet();
        return selected.Count > 0 && Clear(new Preview(expired, 0), selected, roots).RemovedFiles > 0;
    }

    private static Dictionary<Kind, IReadOnlyList<CacheFiles.Entry>> ScanOrdinaryCaches() => new()
    {
        [Kind.Images] = ImageLoader.PreviewDiskCache(),
        [Kind.CurseForgeSearch] = CurseForgeSearchCache.Shared.Preview(),
        [Kind.Versions] = [.. DescribeSingle(VersionHelper.CacheFilePath),
            .. DescribeSingle(LeviLaminaVersionDb.CacheFilePath)],
        [Kind.Translations] = [.. DescribeSingle(TranslationCache.CacheFilePath),
            .. DescribeSingle(McimSummaryCache.CacheFilePath)]
    };

    internal static Result Clear(Preview preview, IReadOnlySet<Kind> selected, IReadOnlyList<string> currentRoots)
    {
        var removed = 0;
        long removedBytes = 0;
        var skipped = 0;
        var packagesBusy = false;
        var indexUpdated = true;

        bool Remove(CacheFiles.Entry file, bool checkForOpenHandle = false)
        {
            if (CacheFiles.TryDelete(file, checkForOpenHandle))
            {
                removed++;
                removedBytes += file.Bytes;
                return true;
            }
            skipped++;
            return false;
        }

        if (selected.Contains(Kind.Images))
            ImageLoader.ClearPreviewedFiles(preview.Files[Kind.Images], file => Remove(file));
        if (selected.Contains(Kind.CurseForgeSearch))
            CurseForgeSearchCache.Shared.ClearPreviewed(() =>
            {
                foreach (var file in preview.Files[Kind.CurseForgeSearch]) Remove(file);
            });
        if (selected.Contains(Kind.Versions))
        {
            foreach (var file in preview.Files[Kind.Versions])
            {
                if (CacheFiles.PathComparer.Equals(file.Path, VersionHelper.CacheFilePath))
                    VersionHelper.ClearPreviewed(() => Remove(file));
                else if (CacheFiles.PathComparer.Equals(file.Path, LeviLaminaVersionDb.CacheFilePath))
                    LeviLaminaVersionDb.ClearPreviewed(() => Remove(file));
                else
                    skipped++;
            }
        }
        if (selected.Contains(Kind.Translations))
            foreach (var file in preview.Files[Kind.Translations])
            {
                if (CacheFiles.PathComparer.Equals(file.Path, McimSummaryCache.CacheFilePath))
                    McimSummaryCache.Shared.ClearPreviewed(() => Remove(file));
                else if (CacheFiles.PathComparer.Equals(file.Path, TranslationCache.CacheFilePath))
                    TranslationCache.ClearPreviewed(() => Remove(file));
                else
                    skipped++;
            }

        if (selected.Contains(Kind.GamePackages))
        {
            var packages = preview.Files[Kind.GamePackages];
            using var lease = GamePackageCacheLease.TryAcquireForCleanup();
            if (lease == null)
            {
                skipped += packages.Count;
                packagesBusy = true;
            }
            else
            {
                var allowed = ResolvePackageDirectories(currentRoots, out _);
                var checkedPaths = new List<string>();
                foreach (var file in packages)
                {
                    if (!allowed.Contains(Path.GetDirectoryName(file.Path)!))
                    {
                        skipped++;
                        continue;
                    }

                    Remove(file, checkForOpenHandle: true);
                    checkedPaths.Add(file.Path);
                }

                indexUpdated = GamePackageCacheIndex.ForgetMissingFiles(checkedPaths, allowed);
            }
        }

        return new Result(removed, removedBytes, skipped, packagesBusy, indexUpdated);
    }

    private static IReadOnlyList<CacheFiles.Entry> DescribeSingle(string path) =>
        CacheFiles.Describe(PathsList.TempPath, path) is { } file ? [file] : [];

    private static HashSet<string> ResolvePackageDirectories(IEnumerable<string> roots, out int unavailable)
    {
        var directories = new HashSet<string>(CacheFiles.PathComparer);
        unavailable = 0;
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;

            try
            {
                var directory = Path.Combine(GameInfoHelper.ResolveGamePath(root), "version_save");
                if (CacheFiles.IsPlainDirectory(directory))
                    directories.Add(directory);
                else if (!CacheFiles.IsKnownMissing(directory))
                    unavailable++;
            }
            catch (Exception ex) when (CacheFiles.IsFileError(ex))
            {
                unavailable++;
            }
        }
        return directories;
    }
}
