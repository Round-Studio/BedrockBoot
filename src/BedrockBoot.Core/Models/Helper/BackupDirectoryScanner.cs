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

using System.Text.Json;
using BedrockBoot.Standard.Entity.Game.Pack.Archive.Backup;

namespace BedrockBoot.Core.Models.Helper;

public readonly record struct BackupScanIssues(int MissingManifests, int InvalidManifests, int UnavailableFolders);

internal static class BackupDirectoryScanner
{
    internal static BackupScanIssues Scan(string backupRoot, CancellationToken token, Action<string, string> visit)
    {
        var root = Path.Combine(backupRoot, "backups");
        if (!CacheFiles.IsPlainDirectory(root, out var reason))
        {
            // The backup tree may not exist at all before the first backup.
            for (var part = root; part != null; part = Path.GetDirectoryName(part))
                if (CacheFiles.IsKnownMissing(part)) return default;
            LogSkipped(root, reason);
            return new(0, 0, 1);
        }

        int missing = 0, invalid = 0, unavailable = 0;
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                token.ThrowIfCancellationRequested();
                if (!CacheFiles.IsPlainDirectory(directory, out reason))
                {
                    LogSkipped(directory, reason);
                    unavailable++;
                    continue;
                }

                var path = Path.Combine(directory, "manifest.json");
                try
                {
                    if (CacheFiles.IsKnownMissing(path))
                    {
                        // Any entry, including a hidden file or a link, makes this non-empty.
                        if (!Directory.EnumerateFileSystemEntries(directory).Any()) continue;
                        LogSkipped(path, "Missing backup manifest");
                        missing++;
                        continue;
                    }
                    if (CacheFiles.Describe(directory, path) == null)
                    {
                        LogSkipped(path, $"Unsafe manifest ({File.GetAttributes(path)})");
                        unavailable++;
                        continue;
                    }

                    using var stream = File.OpenRead(path);
                    var owner = JsonSerializer.Deserialize<BackupManifest>(stream)?.GameFolder;
                    if (string.IsNullOrWhiteSpace(owner)) throw new JsonException("Missing gameFolder.");
                    visit(directory, Path.TrimEndingDirectorySeparator(GameInfoHelper.ResolveGamePath(owner)));
                }
                catch (JsonException ex)
                {
                    LogSkipped(path, $"Invalid backup manifest ({ex.Message})");
                    invalid++;
                }
                catch (Exception ex) when (CacheFiles.IsFileError(ex))
                {
                    LogSkipped(path, ex.Message);
                    unavailable++;
                }
            }
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            LogSkipped(root, ex.Message);
            unavailable++;
        }
        return new(missing, invalid, unavailable);
    }

    private static void LogSkipped(string path, string? reason) =>
        Console.WriteLine($"[InstalledGameStorage] Skipped backup: {path} ({reason})");
}
