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
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Isolation;

namespace BedrockBoot.Models.Helper;

internal static class StorageRefresh
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(CacheFiles.PathComparer);
    internal static SemaphoreSlim Gate(string key) => Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
    internal static event Action<StorageScanCache.Game, bool>? GameUpdated;
    internal static event Action<string, StorageScanCache.Launcher>? LauncherUpdated;

    internal static StorageScanCache.Launcher Summarize(CacheManagement.Preview preview) =>
        new(DateTimeOffset.UtcNow, preview.Files.ToDictionary(pair => pair.Key,
            pair => new StorageScanCache.Amount(pair.Value.Sum(f => f.Bytes), pair.Value.Count)), preview.UnavailableFolders);

    internal static async Task InitializeAsync(string[] roots, bool cleaned)
    {
        try
        {
            var key = StorageScanCache.LauncherKey(roots);
            var gate = Gate(key);
            await gate.WaitAsync();
            try
            {
                if (cleaned || await StorageScanCache.LoadLauncherAsync(key) == null)
                {
                    var summary = Summarize(await Task.Run(() => CacheManagement.Scan(roots)));
                    await StorageScanCache.SaveAsync(key, summary);
                    var launcherUpdated = LauncherUpdated;
                    if (launcherUpdated != null)
                        Dispatcher.UIThread.Post(() => launcherUpdated.Invoke(key, summary));
                }
            }
            finally { gate.Release(); }
        }
        catch (Exception ex) { Console.WriteLine($"[Storage] Launcher scan failed: {ex}"); }

        foreach (var folder in roots.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(CacheFiles.PathComparer))
        {
            try
            {
                var root = Path.TrimEndingDirectorySeparator(GameInfoHelper.ResolveGamePath(folder));
                await UpdateAsync(root, initialize: true);
            }
            catch (Exception ex) { Console.WriteLine($"[Storage] Invalid directory: {ex}"); }
        }
    }

    internal static Task InstanceAsync(string? path, bool removed = false, SharedAssetStorage.Preview? assets = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return Task.CompletedTask;
        path = Path.TrimEndingDirectorySeparator(path);
        var root = Path.GetDirectoryName(Path.GetDirectoryName(path));
        return root == null ? Task.CompletedTask : UpdateAsync(root, path, removed, assets);
    }

    internal static Task InstalledAsync(string folder, string name, bool shared = false)
    {
        try
        {
            var root = Path.TrimEndingDirectorySeparator(GameInfoHelper.ResolveGamePath(folder));
            var path = Path.Combine(GameInfoHelper.GetVersionsPath(root), name);
            return UpdateAsync(root, path, scanAssets: shared);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Storage] Invalid install path: {ex}");
            return Task.CompletedTask;
        }
    }

    internal static Task DirectoryAsync(string root) => UpdateAsync(root, fullScan: true);
    internal static Task AssetsAsync(string root) => UpdateAsync(root);

    private static async Task UpdateAsync(string root, string? path = null, bool removed = false,
        SharedAssetStorage.Preview? assets = null, bool initialize = false, bool scanAssets = false, bool fullScan = false)
    {
        try
        {
            var versions = GameInfoHelper.GetVersionsPath(root);
            if (path != null && !StorageScanCache.IsInstancePath(versions, path)) return;
            if (path != null && !removed && GameInfoHelper.IsDeletingInstance(path)) return;
            var gate = Gate(versions);
            await gate.WaitAsync();
            try
            {
                var old = await StorageScanCache.LoadGameAsync(versions);
                if (initialize && old != null) return;
                var result = await Task.Run(() =>
                {
                    if (old == null || fullScan)
                    {
                        var full = InstalledGameStorage.Scan([root], backupRoot: PathsList.ArchiveBackup,
                            externalFolders: IsolationCore.ExternalStorageFolders);
                        return new StorageScanCache.Game(DateTimeOffset.UtcNow, versions, full, full.Assets?.Unused.Count ?? 0);
                    }

                    var report = old.Report;
                    if (path == null) assets = SharedAssetStorage.Scan(root);
                    else if (removed) report = InstalledGameStorage.ReplaceInstance(report, path, null);
                    else
                    {
                        // Only installs that migrated resources need a fresh object-store scan.
                        var one = InstalledGameStorage.Scan([root], backupRoot: PathsList.ArchiveBackup,
                            externalFolders: IsolationCore.ExternalStorageFolders, onlyInstance: path, scanSharedAssets: scanAssets);
                        if (scanAssets) assets = one.Assets;
                        var entry = one.Instances.FirstOrDefault();
                        if (entry != null || CacheFiles.IsKnownMissing(path))
                            report = InstalledGameStorage.ReplaceInstance(report, path, entry,
                                backupIssues: entry == null ? null : one.BackupIssues);
                    }
                    if (assets != null) report = InstalledGameStorage.ReplaceAssets(report, assets);
                    return old with { Report = report, UnusedCount = assets?.Unused.Count ?? old.UnusedCount, Modified = true };
                });
                var saved = await StorageScanCache.SaveGameAsync(result.ScannedAt, versions, result.Report,
                    result.UnusedCount, result.Modified);
                var gameUpdated = GameUpdated;
                if (gameUpdated != null)
                    await Dispatcher.UIThread.InvokeAsync(() => gameUpdated.Invoke(result, saved));
            }
            finally { gate.Release(); }
        }
        catch (Exception ex) { Console.WriteLine($"[Storage] Refresh failed for {root}: {ex}"); }
    }
}
