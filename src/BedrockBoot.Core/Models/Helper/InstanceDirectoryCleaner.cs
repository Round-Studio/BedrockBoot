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

namespace BedrockBoot.Core.Models.Helper;

/// <summary>
/// 健壮的实例目录递归删除工具：
/// 1. 不跟踪符号链接/联接点（ReparsePoint），只解除链接本身，避免误删隔离或模组外部目标；
/// 2. 自底向上先删普通文件与子目录、最后删 config 目录，降低文件系统监听竞态；
/// 3. 清除普通文件/目录的只读属性，兼容 Windows 超过 260 字符的长路径（\\?\ 前缀）；
/// 4. 对 NTFS delete-pending、杀毒软件或资源管理器的瞬时占用进行重试，仍失败时抛出异常而非静默残留。
/// </summary>
public static class InstanceDirectoryCleaner
{
    private static readonly int[] DefaultRetryDelaysMs = [50, 100, 200, 400, 600, 800];

    public static void DeleteDirectory(string path, CancellationToken cancellationToken = default)
    {
        DeleteDirectory(path, DefaultRetryDelaysMs, cancellationToken);
    }

    internal static void DeleteDirectory(string path, int[] retryDelaysMs,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Instance directory path is empty.", nameof(path));

        var fullPath = NormalizeRootPath(path);
        var ioPath = ToExtendedPath(fullPath);

        if (!Path.Exists(ioPath))
            return;

        Exception? lastError = null;
        var maxAttempts = Math.Max(1, retryDelaysMs.Length + 1);

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lastError = TryDeleteOnce(ioPath, cancellationToken);
            if (!Path.Exists(ioPath))
                return;

            if (attempt < retryDelaysMs.Length)
            {
                var delay = Math.Max(0, retryDelaysMs[attempt]);
                if (delay > 0)
                    Thread.Sleep(delay);
            }
        }

        throw new IOException($"Failed to completely delete instance directory '{fullPath}'.", lastError);
    }

    private static Exception? TryDeleteOnce(string ioPath, CancellationToken cancellationToken)
    {
        Exception? lastError = null;

        try
        {
            var attrs = File.GetAttributes(ioPath);
            if ((attrs & FileAttributes.Directory) == 0 || (attrs & FileAttributes.ReparsePoint) != 0)
            {
                DeleteSingleEntry(ioPath, attrs);
                return null;
            }
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            return ex;
        }

        DeleteDirectoryContents(ioPath, cancellationToken, ref lastError);

        try
        {
            DeleteEmptyDirectory(ioPath);
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            lastError = ex;
        }

        return lastError;
    }

    private static void DeleteDirectoryContents(string directory, CancellationToken cancellationToken,
        ref Exception? lastError)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(directory).ToArray();
        }
        catch (FileNotFoundException)
        {
            return;
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }
        catch (Exception ex) when (CacheFiles.IsFileError(ex))
        {
            lastError = ex;
            return;
        }

        // 先删游戏本体和 data 等大目录，最后删 config，避免监听 config.json 时目录尚未清理完毕。
        Array.Sort(entries, static (a, b) =>
        {
            var aIsConfig = string.Equals(GetFileName(a), "config", StringComparison.OrdinalIgnoreCase);
            var bIsConfig = string.Equals(GetFileName(b), "config", StringComparison.OrdinalIgnoreCase);
            return aIsConfig.CompareTo(bIsConfig);
        });

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            FileAttributes attrs;
            try
            {
                attrs = File.GetAttributes(entry);
            }
            catch (FileNotFoundException)
            {
                continue;
            }
            catch (DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception ex) when (CacheFiles.IsFileError(ex))
            {
                lastError = ex;
                continue;
            }

            var isDirectory = (attrs & FileAttributes.Directory) != 0;
            var isReparsePoint = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isDirectory && !isReparsePoint)
            {
                DeleteDirectoryContents(entry, cancellationToken, ref lastError);
                try
                {
                    DeleteEmptyDirectory(entry);
                }
                catch (FileNotFoundException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (Exception ex) when (CacheFiles.IsFileError(ex))
                {
                    lastError = ex;
                }
            }
            else
            {
                try
                {
                    DeleteSingleEntry(entry, attrs);
                }
                catch (FileNotFoundException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (Exception ex) when (CacheFiles.IsFileError(ex))
                {
                    lastError = ex;
                }
            }
        }
    }

    private static void DeleteSingleEntry(string ioPath, FileAttributes attrs)
    {
        var isDirectory = (attrs & FileAttributes.Directory) != 0;
        var isReparsePoint = (attrs & FileAttributes.ReparsePoint) != 0;

        if (isReparsePoint)
        {
            // 不对符号链接/联接点调用 SetAttributes，避免跟随修改目标文件属性或误删外部内容。
            if (isDirectory)
                Directory.Delete(ioPath, recursive: false);
            else
                File.Delete(ioPath);
            return;
        }

        if (isDirectory)
        {
            DeleteEmptyDirectory(ioPath);
            return;
        }

        if ((attrs & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(ioPath, attrs & ~FileAttributes.ReadOnly);

        try
        {
            File.Delete(ioPath);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
        {
            var current = File.GetAttributes(ioPath);
            if ((current & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw;

            // 非重解析点的普通文件：去掉只读/系统/隐藏属性后再试一次。
            File.SetAttributes(ioPath, FileAttributes.Normal);
            File.Delete(ioPath);
        }
    }

    private static void DeleteEmptyDirectory(string ioPath)
    {
        var attrs = File.GetAttributes(ioPath);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(ioPath, recursive: false);
            return;
        }

        // Windows 上 .NET 删除带 ReadOnly 属性的目录时抛的是 IOException（Access denied），
        // 因此先清 ReadOnly 再删，并在异常分支兜底再试一次。
        if ((attrs & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(ioPath, attrs & ~FileAttributes.ReadOnly);

        try
        {
            Directory.Delete(ioPath, recursive: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
        {
            var current = File.GetAttributes(ioPath);
            if ((current & FileAttributes.ReparsePoint) != 0)
                throw;

            if ((current & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(ioPath, current & ~FileAttributes.ReadOnly);
                Directory.Delete(ioPath, recursive: false);
            }
            else
            {
                throw;
            }
        }
    }

    private static string NormalizeRootPath(string path)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (string.IsNullOrEmpty(Path.GetDirectoryName(fullPath)))
            throw new InvalidOperationException($"Refusing to delete filesystem root: {fullPath}");
        return fullPath;
    }

    private static string ToExtendedPath(string fullPath)
    {
        if (!OperatingSystem.IsWindows())
            return fullPath;

        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            return fullPath;

        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
            return @"\\?\UNC\" + fullPath[2..].Replace('/', '\\');

        return @"\\?\" + fullPath.Replace('/', '\\');
    }

    private static string GetFileName(string ioPath)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(ioPath);
        return Path.GetFileName(trimmed);
    }
}
