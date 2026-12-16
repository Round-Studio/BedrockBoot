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


using BedrockBoot.Models.Global;

namespace BedrockBoot.Core.Models.Helper;

/// <summary>Concurrent installs hold a shared lease. Cleanup needs the exclusive lease.</summary>
public static class GamePackageCacheLease
{
    private static readonly string LockFile = Path.Combine(PathsList.ConfigFolderPath, "GamePackageCache.lock");

    public static async Task<IDisposable?> AcquireForInstallAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(LockFile)!;
        try
        {
            CacheFiles.EnsurePlainDirectory(directory);
            if (!CacheFiles.IsKnownMissing(LockFile) && CacheFiles.Describe(directory, LockFile) == null)
                return null;
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            // The same invalid lock location disables cleanup; don't block normal installation.
            return null;
        }

        for (var attempt = 0; attempt < 50; ++attempt)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryAcquire(LockFile, exclusive: false) is { } lease) return lease;
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        throw new IOException("Could not acquire the game package cache lease.");
    }

    public static IDisposable? TryAcquireForCleanup()
    {
        var lease = TryAcquire(LockFile, exclusive: true);
        if (lease == null) return null;

        // Some Unix file systems or runtime settings do not enforce FileShare locks.
        // Don't clean packages if another handle can still acquire a reader lease.
        using var probe = TryAcquire(LockFile, exclusive: false);
        if (probe == null) return lease;
        lease.Dispose();
        return null;
    }

    internal static FileStream? TryAcquire(string path, bool exclusive)
    {
        try
        {
            var directory = Path.GetDirectoryName(path)!;
            CacheFiles.EnsurePlainDirectory(directory);
            if (CacheFiles.IsKnownMissing(path))
            {
                try
                {
                    using var created = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
                }
                catch (IOException)
                {
                    // Another process may have created it. Validate before opening below.
                }
            }
            if (CacheFiles.Describe(directory, path) == null) return null;
            // FileShare.None is exclusive on Windows and uses an exclusive flock on Linux.
            return new FileStream(path, FileMode.Open, FileAccess.Read, exclusive ? FileShare.None : FileShare.Read);
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            return null;
        }
    }
}
