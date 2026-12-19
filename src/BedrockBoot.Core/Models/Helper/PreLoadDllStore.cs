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
using System.IO;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Core.Models.Helper;

/// <summary>
///     PreLoad.NET.dll 的存取层。
///     组件不再随启动器内嵌分发，唯一来源是启动时从 PreLoad.NET-Release 仓库
///     Release 下载到 <see cref="PathsList.PreLoadDllPath"/> 的更新文件；
///     文件缺失时调用方必须跳过释放与注入（原版启动），严禁往主 EXE 写 import。
///     <para>
///     Debug 构建另有环境变量 <see cref="DebugDllEnvironmentVariable"/>：设置后启动器只认它指定的
///     PreLoad.NET.dll，云端更新整条链路（启动检查、启动前下载、启动器更新前检查）一并停用。
///     Release 构建不读这个变量。
///     </para>
/// </summary>
public static class PreLoadDllStore
{
    /// <summary>
    ///     调试覆盖用的环境变量（仅 Debug 构建生效）：值为本地构建的 PreLoad.NET.dll 路径。
    ///     不需要任何启动参数——设置后启动器释放到游戏实例的一律是这份文件，
    ///     启动器下载的组件原样保留，也不会被云端更新替换。
    /// </summary>
    public const string DebugDllEnvironmentVariable = "BEDROCKBOOT_PRELOAD_DEBUG_DLL";

#if DEBUG
    private static readonly string? DebugDllPath = ResolveDebugDllPath();

    /// <summary>调试覆盖生效时指向本地构建的 PreLoad.NET.dll，否则为 null。</summary>
    public static string? DebugOverridePath => DebugDllPath;

    private static string? ResolveDebugDllPath()
    {
        try
        {
            string? path = Environment.GetEnvironmentVariable(DebugDllEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(path)) return null;

            path = Path.GetFullPath(path.Trim());
            if (!File.Exists(path))
            {
                Console.WriteLine($@"{DebugDllEnvironmentVariable} 指向的文件不存在，忽略调试覆盖：{path}");
                return null;
            }

            Console.WriteLine($@"PreLoad.NET.dll 调试覆盖已启用：{path}（云端更新停用）");
            return path;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取 {DebugDllEnvironmentVariable} 失败，忽略调试覆盖：{ex.Message}");
            return null;
        }
    }
#else
    /// <summary>调试覆盖生效时指向本地构建的 PreLoad.NET.dll，否则为 null；Release 构建恒为 null。</summary>
    public static string? DebugOverridePath => null;
#endif

    /// <summary>
    ///     云端更新是否停用：调试覆盖生效时为 true。此时启动器不检查、不下载、不替换云端组件，
    ///     PreLoad.NET 只用 <see cref="DebugOverridePath"/> 指向的文件。
    /// </summary>
    public static bool IsCloudUpdateDisabled => DebugOverridePath is not null;

    /// <summary>本地是否已有可用的 PreLoad.NET.dll</summary>
    public static bool HasUpdatedDll() =>
        DebugOverridePath is not null ||
        File.Exists(PathsList.PreLoadDllPath) && new FileInfo(PathsList.PreLoadDllPath).Length > 0;

    /// <summary>
    ///     获取应释放到游戏实例的 PreLoad.NET.dll 字节。
    ///     文件缺失时抛出异常，由调用方兜底（跳过注入）。
    /// </summary>
    public static byte[] GetDllBytes() => File.ReadAllBytes(DebugOverridePath ?? PathsList.PreLoadDllPath);

    /// <summary>
    ///     用下载得到的新 DLL 替换本地文件。
    ///     做轻量校验（AOT 产物应在兆级），防止把截断/错误响应落地后污染释放链路。
    /// </summary>
    public static void ReplaceDll(byte[] bytes)
    {
        // 调试覆盖生效时各更新入口都已提前跳过；这里是最后一道闸，保证下载目录不被改动
        if (IsCloudUpdateDisabled)
        {
            Console.WriteLine($@"{DebugDllEnvironmentVariable} 已设置，忽略云端下发的 PreLoad.NET.dll");
            return;
        }

        if (bytes == null || bytes.Length < 1024 * 1024)
            throw new InvalidOperationException(
                string.Format(Localizer.Get("Task.PreLoad.Update.InvalidPackage"), bytes?.Length ?? 0));

        Directory.CreateDirectory(PathsList.PreLoadPath);

        // 先写临时文件再原子替换，避免写一半被 GetDllBytes 读走
        var tempPath = PathsList.PreLoadDllPath + ".tmp";
        File.WriteAllBytes(tempPath, bytes);
        if (File.Exists(PathsList.PreLoadDllPath)) File.Delete(PathsList.PreLoadDllPath);
        File.Move(tempPath, PathsList.PreLoadDllPath);

        Console.WriteLine($@"PreLoad.NET.dll 更新完毕（{bytes.Length} 字节）");
    }
}
