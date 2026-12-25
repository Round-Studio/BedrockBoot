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

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BedrockBoot.Core.Models.Helper;

/// <summary>
/// 导入时只访问本地普通目录。Windows 下逐级打开并保持父目录句柄，
/// 在枚举或打开子项完成之前禁止替换目录或写入重解析点。
/// </summary>
internal sealed class PclSeDirectory : IDisposable
{
    private readonly List<SafeFileHandle> _handles = new();
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const uint GenericRead = 0x80000000;
    // 仅请求 FILE_READ_ATTRIBUTES 不参与 Windows 共享检查，无法阻止目录被重命名。
    private const uint ListDirectory = 0x01;
    private const uint ReadAttributes = 0x80;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, FileShare share,
        IntPtr security, FileMode mode, uint flags, IntPtr template);

    private PclSeDirectory(string path) => FullName = path;

    public string FullName { get; }

    public static string? Normalize(string? path, string? relativeTo = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim();
        if (path.StartsWith(@"\\") || path.StartsWith("//") || path.Contains("://")) return null;

        try
        {
            var full = relativeTo == null ? Path.GetFullPath(path) : Path.GetFullPath(path, relativeTo);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return null;
            if (OperatingSystem.IsWindows() &&
                (root.Length != 3 || root[1] != ':' || full.AsSpan(3).Contains(':') ||
                 new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable)))
                return null;

            return Path.TrimEndingDirectorySeparator(full);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    public static PclSeDirectory? Open(string path)
    {
        var full = Normalize(path);
        if (full == null) return null;

        var directory = new PclSeDirectory(full);
        var success = false;
        try
        {
            var current = Path.GetPathRoot(full)!;
            foreach (var segment in full[current.Length..].Split(Path.DirectorySeparatorChar,
                         StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                FileAttributes attributes;
                if (OperatingSystem.IsWindows())
                {
                    var handle = CreateFileW(current, ListDirectory | ReadAttributes, FileShare.Read, IntPtr.Zero,
                        FileMode.Open, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
                    directory._handles.Add(handle);
                    if (handle.IsInvalid) return null;
                    attributes = File.GetAttributes(handle);
                }
                else
                {
                    attributes = File.GetAttributes(current);
                }

                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    return null;
            }

            success = true;
            return directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (!success) directory.Dispose();
        }
    }

    // 只接受当前目录下的文件名。直接读取已验证的句柄，避免检查后重新按路径打开。
    public FileStream? OpenFile(string name)
    {
        if (name != Path.GetFileName(name)) return null;
        var path = Path.Combine(FullName, name);
        SafeFileHandle? handle = null;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
                return File.OpenRead(path);
            }

            handle = CreateFileW(path, GenericRead, FileShare.Read, IntPtr.Zero, FileMode.Open,
                OpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid || (File.GetAttributes(handle) & FileAttributes.ReparsePoint) != 0) return null;
            var stream = new FileStream(handle, FileAccess.Read);
            handle = null; // 由 FileStream 释放
            return stream;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    public void Dispose()
    {
        for (var i = _handles.Count - 1; i >= 0; i--) _handles[i].Dispose();
        _handles.Clear();
    }
}
