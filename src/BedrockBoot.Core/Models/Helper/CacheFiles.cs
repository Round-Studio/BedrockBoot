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

/// <summary>Non-recursive operations on launcher-owned cache files.</summary>
public static class CacheFiles
{
    public sealed record Entry(string Path, long Bytes, DateTime LastWriteUtc, DateTime CreationUtc);
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private const FileAttributes UnsafeAttributes = FileAttributes.ReparsePoint | FileAttributes.Offline |
                                                   FileAttributes.Device;

    // 用户目录本身及其以上属于用户/系统自身的重定向配置（例如 C:\Users 是指向其它盘的 Junction、
    // 配置文件目录整体迁移等），不在启动器可控范围内；安全检查到用户目录即止，
    // 否则重定向过用户目录的机器上所有缓存/存档写入都会被误判为不安全目录。
    private static readonly string? TrustedBoundary = ResolveTrustedBoundary();

    private static string? ResolveTrustedBoundary()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(profile)) return null;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile));
        var root = Path.GetPathRoot(full);
        return string.IsNullOrEmpty(root) || PathComparer.Equals(full, Path.TrimEndingDirectorySeparator(root))
            ? null
            : full;
    }

    public static bool IsPlainDirectory(string path) => IsPlainDirectory(path, out _);

    internal static bool IsPlainDirectory(string path, out string? reason)
    {
        reason = null;
        try
        {
            for (DirectoryInfo? directory = new(Path.GetFullPath(path)); directory != null;
                 directory = directory.Parent)
            {
                var attributes = File.GetAttributes(directory.FullName);
                if ((attributes & UnsafeAttributes) != 0 || !attributes.HasFlag(FileAttributes.Directory))
                {
                    reason = $"{directory.FullName}: {attributes}";
                    return false;
                }

                if (TrustedBoundary != null &&
                    PathComparer.Equals(Path.TrimEndingDirectorySeparator(directory.FullName), TrustedBoundary))
                    break;
            }
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            reason = ex.Message;
            return false;
        }
    }

    public static Entry? Describe(string directory, string path)
    {
        try
        {
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            path = Path.GetFullPath(path);
            if (!PathComparer.Equals(directory, Path.GetDirectoryName(path)) || !IsPlainDirectory(directory))
                return null;

            var attributes = File.GetAttributes(path);
            if ((attributes & (UnsafeAttributes | FileAttributes.Directory)) != 0) return null;
            var info = new FileInfo(path);
            return new Entry(path, info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return null;
        }
    }

    public static IReadOnlyList<Entry> Enumerate(string directory, Func<string, bool> nameMatches)
    {
        var files = new List<Entry>();
        if (!IsPlainDirectory(directory)) return files;

        try
        {
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                if (nameMatches(Path.GetFileName(path)) && Describe(directory, path) is { } file)
                    files.Add(file);
            }
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            Console.WriteLine($"Cache scan incomplete: {ex.Message}");
        }
        return files;
    }

    public static bool TryDelete(Entry previewed, bool checkForOpenHandle = false)
    {
        var directory = Path.GetDirectoryName(previewed.Path)!;
        if (Describe(directory, previewed.Path) != previewed) return false;
        try
        {
            if (checkForOpenHandle)
            {
                // An extra check for other applications that participate in file sharing.
                // The package-store lease covers the entire BedrockBoot install, not just an open handle.
                using (File.Open(previewed.Path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                if (Describe(directory, previewed.Path) != previewed) return false;
            }
            File.Delete(previewed.Path);
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return false;
        }
    }

    public static bool IsKnownMissing(string path)
    {
        try
        {
            if (!IsPlainDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!)) return false;
            File.GetAttributes(path);
            return false;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            // An unavailable drive or unreadable path is not proof that the file was removed.
            return false;
        }
    }

    public static void WriteAtomically(string path, byte[] data)
    {
        var directory = Path.GetDirectoryName(path)!;
        EnsurePlainDirectory(directory);

        var temporary = Path.Combine(directory, $".bb-cache-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(data);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (IsFileError(ex)) { }
        }
    }

    public static void EnsurePlainDirectory(string path)
    {
        var missing = new Stack<string>();
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (IsKnownMissingDirectory(current.FullName))
        {
            missing.Push(current.FullName);
            current = current.Parent ?? throw new IOException("Cache directory root is unavailable.");
        }

        if (!IsPlainDirectory(current.FullName)) throw new IOException("Unsafe cache directory.");
        while (missing.TryPop(out var folder))
        {
            Directory.CreateDirectory(folder);
            if (!IsPlainDirectory(folder)) throw new IOException("Unsafe cache directory.");
        }
    }

    private static bool IsKnownMissingDirectory(string path)
    {
        try
        {
            File.GetAttributes(path);
            return false;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
    }

    public static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
