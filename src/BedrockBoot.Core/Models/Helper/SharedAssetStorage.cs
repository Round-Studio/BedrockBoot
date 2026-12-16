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

using System.Security.Cryptography;
using System.Text.Json;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Config;
using BedrockBoot.Standard.Entity.Info.Data;
using BedrockLauncher.Core;
using Round.SDK.Entity;

namespace BedrockBoot.Core.Models.Helper;

/// <summary>References are scoped to one game root. Version indexes for removed instances are not live roots.</summary>
public static class SharedAssetStorage
{
    public enum Issue { Busy, Missing, Invalid, Unreadable, Incomplete }
    public sealed record Diagnostic(Issue Reason, string Path);

    public sealed record Preview(string Root, long TotalBytes, IReadOnlyList<CacheFiles.Entry> Unused,
        bool Incomplete, bool ReferencesUnknown)
    {
        public Diagnostic? Problem { get; init; }
        public long UnusedBytes => Unused.Sum(file => file.Bytes);
    }

    public sealed record Result(int Removed, long Bytes, int Skipped, bool Cancelled);

    // Launcher migration, restoration and cleanup share this per-root, cross-process lock.
    private static string LockPath(string root) => Path.Combine(root, "config", "BedrockBoot2", "SharedAssets.lock");

    public static IDisposable BeginChange(string root)
    {
        if (!CacheFiles.IsPlainDirectory(root)) throw new IOException(root);
        return GamePackageCacheLease.TryAcquire(LockPath(root), exclusive: true) ?? throw new IOException(root);
    }

    public static Preview Scan(string root, CancellationToken token = default) =>
        Inspect(Path.TrimEndingDirectorySeparator(GameInfoHelper.ResolveGamePath(root)), token, false);

    private static Preview Inspect(string root, CancellationToken token, bool locked)
    {
        var assets = Path.Combine(root, GameFolderConfig.AssetsDirectory);
        Diagnostic? problem = null;
        void Warn(Issue reason, string path, Exception? error = null)
        {
            if (problem != null) return;
            problem = new Diagnostic(reason, path);
            Console.WriteLine($"[SharedAssetStorage] Cleanup paused. Root={root} Reason={reason} Path={path}" +
                              (error == null ? "" : $" {error.GetType().Name}: {error.Message}"));
        }
        if (!CacheFiles.IsPlainDirectory(assets))
        {
            var inaccessible = !CacheFiles.IsKnownMissing(assets);
            if (inaccessible) Warn(Issue.Incomplete, assets);
            return new(root, 0, [], inaccessible, inaccessible) { Problem = problem };
        }

        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unknown = false;
        var incomplete = false;
        long bytes = 0;
        var unused = new List<CacheFiles.Entry>();
        var location = assets;
        try
        {
            if (!locked && File.Exists(LockPath(root)))
            {
                using var probe = GamePackageCacheLease.TryAcquire(LockPath(root), exclusive: false);
                if (probe == null)
                {
                    unknown = true;
                    Warn(Issue.Busy, LockPath(root));
                }
            }
            if (!unknown && !CacheFiles.IsKnownMissing(Path.Combine(assets, "objects")))
                CollectReferences(root, assets, references, token, ref location);
        }
        catch (Exception e) when (CacheFiles.IsFileError(e) || e is JsonException or FormatException or OverflowException or InvalidDataException)
        {
            unknown = true;
            var reason = e switch
            {
                FileNotFoundException or DirectoryNotFoundException => Issue.Missing,
                JsonException or FormatException or OverflowException or InvalidDataException => Issue.Invalid,
                _ => Issue.Unreadable
            };
            Warn(reason, location, e);
        }

        var objects = Path.Combine(assets, "objects");
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(assets));
        try
        {
            while (pending.TryPop(out var directory))
            {
                token.ThrowIfCancellationRequested();
                location = directory.FullName;
                if (!CacheFiles.IsPlainDirectory(location))
                {
                    incomplete = true;
                    Warn(Issue.Incomplete, location);
                    continue;
                }
                var bucket = CacheFiles.PathComparer.Equals(directory.Parent?.FullName, objects) && directory.Name.Length == 2;
                foreach (var item in directory.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if ((item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0)
                    {
                        incomplete = true;
                        Warn(Issue.Incomplete, item.FullName);
                        continue;
                    }
                    if (item is DirectoryInfo child) pending.Push(child);
                    else if (item is FileInfo file)
                    {
                        bytes += file.Length;
                        var name = file.Name;
                        if (!unknown && bucket && IsHash(name) && name.StartsWith(directory.Name, StringComparison.Ordinal)
                            && !references.Contains(name))
                            unused.Add(new(file.FullName, file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc));
                    }
                }
            }
        }
        catch (Exception e) when (CacheFiles.IsFileError(e))
        {
            incomplete = true;
            Warn(Issue.Incomplete, location, e);
        }

        if (incomplete || unknown) unused.Clear();
        return new(root, bytes, unused, incomplete, unknown) { Problem = problem };
    }

    private static bool IsHash(string? hash) => hash is { Length: 40 } && hash.All(Uri.IsHexDigit);

    private static void CollectReferences(string root, string assets, HashSet<string> live, CancellationToken token,
        ref string location)
    {
        location = GameInfoHelper.GetVersionsPath(root);
        if (!CacheFiles.IsPlainDirectory(location)) throw new IOException("Instance directory is inaccessible or linked.");
        var indexes = new HashSet<string>(CacheFiles.PathComparer);
        // A root can have been used by more than one launcher format.
        foreach (var name in new[] { "bedrock_versions", "versions" })
        {
            var parent = Path.Combine(root, name);
            location = parent;
            if (CacheFiles.IsKnownMissing(parent)) continue;
            if (!CacheFiles.IsPlainDirectory(parent)) throw new IOException(parent);
            foreach (var instance in Directory.EnumerateDirectories(parent))
            {
                token.ThrowIfCancellationRequested();
                var directory = Path.Combine(instance, "config", "BedrockBoot2");
                var configFile = Path.Combine(directory, "config.json");
                location = configFile;
                RequireFile(configFile);
                var version = ConfigEntity<VersionConfig>.JsonDeserialize(File.ReadAllText(configFile));
                if (string.IsNullOrWhiteSpace(version?.Info?.Version)) throw new InvalidDataException(configFile);
                var local = Path.Combine(directory, "assets_index.json");
                // Restoration can use the version index even when a local index exists.
                // Retain the union so neither source loses referenced objects.
                var hasLocal = !CacheFiles.IsKnownMissing(local);
                if (hasLocal)
                {
                    location = local;
                    ReadIndex(local, live, token);
                }
                if (version.Info.BuildType == MinecraftBuildTypeVersion.UWP) continue;

                // A late config save can recreate a removed instance. Only ignore the exact
                // config-only tree, never a partial install or an instance with a local index.
                if (!hasLocal && IsConfigOnlyDirectory(instance, directory, configFile))
                {
                    Console.WriteLine($"[SharedAssetStorage] Skipping config-only directory: {instance}");
                    continue;
                }

                var fallback = Path.Combine(assets, "indexes", version.GetVersionHash() + ".json");
                if (indexes.Contains(fallback)) continue;
                location = fallback;
                try
                {
                    ReadIndex(fallback, live, token);
                    indexes.Add(fallback);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    if (hasLocal) continue;
                    throw new FileNotFoundException($"Both indexes are missing for {instance}. Local index: {local}", fallback, ex);
                }
            }
        }
    }

    private static bool IsConfigOnlyDirectory(string instance, string directory, string configFile)
    {
        // RequireFile already checked the file and its parents for links. Enumerate every
        // entry (including hidden files) and let access errors pause cleanup.
        static bool ContainsOnly(string parent, string entry) =>
            Directory.EnumerateFileSystemEntries(parent).SequenceEqual([entry], CacheFiles.PathComparer);

        var config = Path.Combine(instance, "config");
        return ContainsOnly(instance, config) && ContainsOnly(config, directory) && ContainsOnly(directory, configFile);
    }

    private static void RequireFile(string path)
    {
        if (CacheFiles.Describe(Path.GetDirectoryName(path)!, path) != null) return;
        // A newly imported instance may not even have a config/BedrockBoot2 directory.
        // Report an absent ancestor separately from a link or an access failure.
        for (string? part = path; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
        {
            if (CacheFiles.IsKnownMissing(part))
                throw new FileNotFoundException($"Required file or directory missing: {part}", path);
            if (CacheFiles.IsPlainDirectory(part)) break;
        }
        throw new IOException("Required file or its parent is inaccessible or linked.");
    }

    private static void ReadIndex(string path, HashSet<string> live, CancellationToken token)
    {
        RequireFile(path);
        using var stream = File.OpenRead(path);
        var files = JsonSerializer.Deserialize<List<InstanceDataFileInfo>>(stream);
        if (files is not { Count: > 0 }) throw new InvalidDataException("Empty asset index.");
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (!IsHash(file?.Hash) || string.IsNullOrWhiteSpace(file!.FileName))
                throw new InvalidDataException("Invalid asset hash or file name.");
            live.Add(file.Hash!);
        }
    }

    public static Result Clean(Preview preview, CancellationToken token, Action<int, int>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        var root = preview.Root;
        if (!GameInfoHelper.IsGameFolderRegistered(root) || preview.ReferencesUnknown || preview.Incomplete)
            throw new IOException(root);
        using var installs = GamePackageCacheLease.TryAcquireForCleanup() ?? throw new IOException(root);
        using var exclusive = BeginChange(root);
        using var probe = GamePackageCacheLease.TryAcquire(LockPath(root), exclusive: false);
        if (probe != null) throw new IOException(root);

        // Never trust a path supplied by a previous preview. Use only newly enumerated, unchanged objects.
        var current = Inspect(root, token, true);
        if (current.Incomplete || current.ReferencesUnknown) throw new IOException(root);
        var candidates = current.Unused.ToHashSet();
        var removed = 0;
        long bytes = 0;
        var count = preview.Unused.Count;
        var lastPercent = -1;
        for (var i = 0; i < count; i++)
        {
            if (token.IsCancellationRequested) break;
            var file = preview.Unused[i];
            try
            {
                if (candidates.Remove(file) && CacheFiles.Describe(Path.GetDirectoryName(file.Path)!, file.Path) == file)
                {
                    string hash;
                    using (var stream = File.OpenRead(file.Path))
                        hash = Convert.ToHexStringLower(SHA1.HashData(stream));
                    if (token.IsCancellationRequested) break;
                    if (hash == Path.GetFileName(file.Path) && CacheFiles.TryDelete(file, checkForOpenHandle: true))
                    {
                        removed++;
                        bytes += file.Bytes;
                    }
                }
            }
            catch (Exception e) when (CacheFiles.IsFileError(e)) { /* In use or changed since preview. */ }
            var percent = (int)((i + 1L) * 100 / count);
            if (percent != lastPercent) progress?.Invoke(i + 1, count);
            lastPercent = percent;
        }
        return new(removed, bytes, count - removed, token.IsCancellationRequested);
    }
}
