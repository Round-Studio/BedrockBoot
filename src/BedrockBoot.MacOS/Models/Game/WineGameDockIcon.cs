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
using Avalonia.Platform;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Helper;

namespace BedrockBoot.MacOS.Models.Game;

internal static class WineGameDockIcon
{
    private const int MaxSourceBytes = 16 * 1024 * 1024;
    private const int MaxBackupBytes = 24 * 1024 * 1024;
    private static readonly object Sync = new();

    internal static void TryApply(string exePath, VersionConfig instance, Action<string>? log = null)
    {
        try
        {
            var source = InstanceIconHelper.GetIconUrl(instance);
            var fallback = InstanceIconHelper.GetDefaultIconUrl(instance);
            try
            {
                Apply(exePath, ReadSource(source, instance.VersionPath), InstanceIconHelper.IsPixelArt(source));
            }
            catch (Exception ex) when (source != fallback && ex is InvalidDataException or FileNotFoundException
                                       or DirectoryNotFoundException or UnauthorizedAccessException or NotSupportedException)
            {
                Apply(exePath, ReadSource(fallback, instance.VersionPath), InstanceIconHelper.IsPixelArt(fallback));
            }
        }
        catch (Exception ex)
        {
            // Cosmetic only: a missing asset, unsupported PE, or locked file must not prevent launching.
            log?.Invoke($"[wine] 跳过 macOS 游戏 Dock 图标：{ex.Message}");
        }
    }

    internal static string BackupPath(string exePath) => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(exePath))!, "config", "BedrockBoot2", "macos-game-icon.json");

    internal static bool Apply(string exePath, byte[] source, bool pixelArt)
    {
        lock (Sync)
        {
            using var stream = OpenExecutable(exePath);
            var slots = WineIconResources.Read(stream);
            var replacements = slots.Select(slot =>
                MacOSGameIconRenderer.RenderDib(slot.Data, source, pixelArt)).ToArray();
            if (slots.Select((slot, i) => slot.Data.AsSpan().SequenceEqual(replacements[i])).All(equal => equal))
                return false;

            var path = BackupPath(exePath);
            var backup = ReadBackup(path, stream, slots);
            WriteTransition(stream, path, backup, slots, replacements);
            return true;
        }
    }

    internal static bool Restore(string exePath)
    {
        lock (Sync)
        {
            using var stream = OpenExecutable(exePath);
            var slots = WineIconResources.Read(stream);
            var path = BackupPath(exePath);
            if (!File.Exists(path)) return false;
            var backup = ReadBackup(path, stream, slots);
            var originals = backup.Slots.Select(slot => slot.Original).ToArray();
            if (slots.Select((slot, i) => slot.Data.AsSpan().SequenceEqual(originals[i])).All(equal => equal))
                return false;
            WriteTransition(stream, path, backup, slots, originals);
            return true;
        }
    }

    private static FileStream OpenExecutable(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var file = CacheFiles.Describe(directory, path);
        if (file == null || File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            throw new IOException("游戏 exe 必须是可写的普通文件，不能是符号链接。");
        return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static byte[] ReadSource(string source, string? instancePath)
    {
        using var stream = source.StartsWith("avares://", StringComparison.Ordinal)
            ? AssetLoader.Open(new Uri(source))
            : File.OpenRead(LocalPath(source, instancePath));
        if (stream.CanSeek && stream.Length > MaxSourceBytes)
            throw new InvalidDataException("实例图标文件过大。");
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            if (output.Length + count > MaxSourceBytes)
                throw new InvalidDataException("实例图标文件过大。");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private static string LocalPath(string source, string? instancePath)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            if (!uri.IsFile) throw new NotSupportedException("游戏 Dock 图标仅支持本地文件。");
            return uri.LocalPath;
        }
        return Path.GetFullPath(source, instancePath ?? Environment.CurrentDirectory);
    }

    private static Backup ReadBackup(string path, FileStream stream, IReadOnlyList<WineIconResources.Slot> slots)
    {
        var identity = Identity(stream, slots);
        if (new FileInfo(path).LinkTarget != null || Directory.Exists(path))
            throw new IOException("图标备份不能是链接或目录。");
        if (!File.Exists(path))
            return new Backup
            {
                FileLength = stream.Length,
                Identity = identity,
                Slots = slots.Select(slot => new BackupSlot
                {
                    Offset = slot.Offset,
                    Original = slot.Data,
                    OriginalHash = Hash(slot.Data),
                    Before = slot.Data,
                    Target = slot.Data
                }).ToArray()
            };

        var file = CacheFiles.Describe(Path.GetDirectoryName(path)!, path);
        if (file == null || file.Bytes > MaxBackupBytes)
            throw new InvalidDataException("图标备份文件无效。");
        var backup = JsonSerializer.Deserialize<Backup>(File.ReadAllBytes(path))
                     ?? throw new InvalidDataException("无法读取原始图标备份。");
        if (backup.Schema != 1 || backup.FileLength != stream.Length || backup.Identity != identity
            || backup.Slots == null || backup.Slots.Length != slots.Count)
            throw new InvalidDataException("游戏 exe 已改变，保留旧图标备份并跳过修补。");
        for (var i = 0; i < slots.Count; i++)
        {
            var saved = backup.Slots[i];
            var current = slots[i];
            if (saved == null || saved.Offset != current.Offset
                || saved.Original == null || saved.Before == null || saved.Target == null
                || saved.Original.Length != current.Data.Length || saved.Before.Length != current.Data.Length
                || saved.Target.Length != current.Data.Length || Hash(saved.Original) != saved.OriginalHash
                || !saved.Original.AsSpan(0, 40).SequenceEqual(current.Data.AsSpan(0, 40))
                || !saved.Before.AsSpan(0, 40).SequenceEqual(current.Data.AsSpan(0, 40))
                || !saved.Target.AsSpan(0, 40).SequenceEqual(current.Data.AsSpan(0, 40))
                || !IsKnownState(current.Data, saved))
                throw new InvalidDataException("图标数据或备份已改变，未覆盖现有文件。");
        }
        return backup;
    }

    private static bool IsKnownState(byte[] current, BackupSlot saved)
    {
        if (current.AsSpan().SequenceEqual(saved.Original)) return true;
        // A previous launch may have stopped during a range write. Only accept bytes from its recorded transition.
        for (var i = 0; i < current.Length; i++)
            if (current[i] != saved.Before[i] && current[i] != saved.Target[i]) return false;
        return true;
    }

    private static void WriteTransition(FileStream stream, string path, Backup backup,
        IReadOnlyList<WineIconResources.Slot> slots, byte[][] replacements)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            backup.Slots[i].Before = slots[i].Data;
            backup.Slots[i].Target = replacements[i];
        }
        SaveBackup(path, backup);
        try
        {
            for (var i = 0; i < slots.Count; i++)
            {
                stream.Position = slots[i].Offset;
                stream.Write(replacements[i]);
            }
            stream.Flush(flushToDisk: true);
        }
        catch
        {
            // Keep the persisted transition for recovery even if rolling back the short writes fails.
            foreach (var slot in slots)
            {
                stream.Position = slot.Offset;
                stream.Write(slot.Data);
            }
            stream.Flush(flushToDisk: true);
            throw;
        }
    }

    private static void SaveBackup(string path, Backup backup)
    {
        var directory = Path.GetDirectoryName(path)!;
        CacheFiles.EnsurePlainDirectory(directory);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(backup);
        if (bytes.Length > MaxBackupBytes) throw new InvalidDataException("图标备份文件过大。");
        var temporary = Path.Combine(directory, $".bb-game-icon-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static string Identity(FileStream stream, IReadOnlyList<WineIconResources.Slot> slots)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long start = 0;
        // Exclude icon payloads, but bind backups to every other byte of this exact executable.
        foreach (var slot in slots)
        {
            Append(start, slot.Offset);
            start = slot.Offset + slot.Data.Length;
        }
        Append(start, stream.Length);
        return Convert.ToHexString(hash.GetHashAndReset());

        void Append(long from, long to)
        {
            stream.Position = from;
            while (stream.Position < to)
            {
                var count = (int)Math.Min(buffer.Length, to - stream.Position);
                stream.ReadExactly(buffer.AsSpan(0, count));
                hash.AppendData(buffer, 0, count);
            }
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private sealed class Backup
    {
        public int Schema { get; set; } = 1;
        public long FileLength { get; set; }
        public string Identity { get; set; } = "";
        public BackupSlot[] Slots { get; set; } = [];
    }

    private sealed class BackupSlot
    {
        public long Offset { get; set; }
        public byte[] Original { get; set; } = [];
        public string OriginalHash { get; set; } = "";
        public byte[] Before { get; set; } = [];
        public byte[] Target { get; set; } = [];
    }
}
