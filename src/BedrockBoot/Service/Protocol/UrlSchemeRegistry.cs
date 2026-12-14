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
using System.Runtime.InteropServices;
using BedrockBoot.Service.Protocol.Schemes;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace BedrockBoot.Service.Protocol;

/// <summary>
///     URL 协议头的通用注册器：唯一的注册表写入点。
///     按 <see cref="IUrlScheme"/> 清单执行注册/卸载，注册逻辑与具体协议解耦——
///     新增协议头只需提供一份清单实现。
/// </summary>
public static class UrlSchemeRegistry
{
    private const string RegisteredApplicationsPath = @"Software\RegisteredApplications";

#if WINDOWS
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
#endif

    /// <summary>
    ///     注册协议头到注册表（仅 Windows，幂等，可在每次启动时调用以自修复）
    /// </summary>
    public static void Register(IUrlScheme scheme)
    {
#if WINDOWS
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                Console.WriteLine(@"无法获取可执行文件路径，协议注册失败");
                return;
            }

            // 散包调试（dotnet BedrockBoot.dll）时 ProcessPath 是 dotnet host，
            // 写入它会让 shell 激活变成"dotnet.exe -xxx url"（缺目标程序）静默退出。
            // 此时跳过改写，保留上次 apphost exe（发布版/直接运行 exe）写入的正确命令。
            if (IsDotNetHost(exePath))
            {
                Console.WriteLine($@"散包调试运行（{exePath}），跳过协议 {scheme.Scheme}:// 注册改写");
                return;
            }

            var protocolRoot = $@"Software\Classes\{scheme.Scheme}";

            using (var key = Registry.CurrentUser.CreateSubKey(protocolRoot))
            {
                key.SetValue("", scheme.Description);
                key.SetValue("URL Protocol", "");

                using (var defaultIcon = key.CreateSubKey("DefaultIcon"))
                    defaultIcon.SetValue("", $"\"{exePath}\",0");

                using (var command = key.CreateSubKey(@"shell\open\command"))
                    command.SetValue("", $"\"{exePath}\" {scheme.CliSwitch} \"%1\"");
            }

            // Windows 10/11 默认应用关联；各协议头用独立 Capabilities 子键，
            // 且 URLAssociations 的值必须是真实存在的 ProgId 名（即协议头本身），
            // 写显示文本会让 shell 无法解析关联（ERROR_NO_ASSOCIATION）
            using (var capabilities = Registry.CurrentUser.CreateSubKey(scheme.CapabilitiesPath))
            {
                capabilities.SetValue("ApplicationName", scheme.Description);
                capabilities.SetValue("ApplicationDescription", scheme.Description);

                using (var associations = capabilities.CreateSubKey("URLAssociations"))
                    associations.SetValue(scheme.Scheme, scheme.Scheme);
            }

            using (var registeredApps = Registry.CurrentUser.CreateSubKey(RegisteredApplicationsPath))
            {
                // 条目名固定、显示名随语言：换语言只更新描述，不在系统里堆出重复条目
                RemoveEntriesByCapabilities(registeredApps, scheme.CapabilitiesPath, scheme.RegistryName);
                registeredApps.SetValue(scheme.RegistryName, scheme.CapabilitiesPath);
            }

            // 通知 shell 关联已变更，强制其重新扫描，否则本次会话内
            // 浏览器/ShellExecute 激活协议可能仍命中缓存的旧关联而静默失败
            NotifyShellAssociationChanged();

            Console.WriteLine($@"协议 {scheme.Scheme}:// 注册成功 ({exePath})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"协议 {scheme.Scheme}:// 注册失败: {ex.Message}");
        }
#endif
    }

    /// <summary>
    ///     移除协议头注册（仅 Windows）。同时清理 Classes 键与默认应用关联 Capabilities，
    ///     并通知 shell 刷新关联缓存，浏览器与系统即不再识别该协议。
    /// </summary>
    public static void Unregister(IUrlScheme scheme)
    {
#if WINDOWS
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{scheme.Scheme}", false);
            Registry.CurrentUser.DeleteSubKeyTree(scheme.CapabilitiesPath, false);

            using (var registeredApps = Registry.CurrentUser.OpenSubKey(RegisteredApplicationsPath, true))
            {
                if (registeredApps != null)
                {
                    registeredApps.DeleteValue(scheme.RegistryName, false);
                    RemoveEntriesByCapabilities(registeredApps, scheme.CapabilitiesPath, null);
                }
            }

            NotifyShellAssociationChanged();

            Console.WriteLine($@"协议 {scheme.Scheme}:// 注册已移除");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"卸载协议 {scheme.Scheme}:// 失败: {ex.Message}");
        }
#endif
    }

    /// <summary>
    ///     按清单逐一注册全部协议头
    /// </summary>
    public static void RegisterAll()
    {
        foreach (var scheme in BedrockbootUrlProtocol.Schemes)
            Register(scheme);
    }

    /// <summary>
    ///     按清单逐一卸载全部协议头
    /// </summary>
    public static void UnregisterAll()
    {
        foreach (var scheme in BedrockbootUrlProtocol.Schemes)
            Unregister(scheme);
    }

#if WINDOWS
    /// <summary>
    ///     清掉 RegisteredApplications 下指向同一个 Capabilities 的其他条目名。
    /// </summary>
    /// <remarks>
    ///     早期版本直接把协议描述当条目名写入，描述改为随语言变化后，
    ///     这些旧条目会变成指向同一 Capabilities 的残留项（系统“默认应用”里出现重复条目），
    ///     因此在注册（自修复）与卸载时都按 Capabilities 路径回收一次。
    /// </remarks>
    private static void RemoveEntriesByCapabilities(RegistryKey registeredApps, string capabilitiesPath,
        string? keepName)
    {
        foreach (var name in registeredApps.GetValueNames())
        {
            if (keepName != null && string.Equals(name, keepName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (string.Equals(registeredApps.GetValue(name) as string, capabilitiesPath,
                    StringComparison.OrdinalIgnoreCase))
                registeredApps.DeleteValue(name, false);
        }
    }
#endif

    /// <summary>
    ///     通知 shell 文件关联已变更（SHCNE_ASSOCCHANGED），使其丢弃关联缓存。
    /// </summary>
    private static void NotifyShellAssociationChanged()
    {
        try
        {
#if WINDOWS
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
#endif
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"关联变更通知发送失败（不影响注册）: {ex.Message}");
        }
    }

    /// <summary>
    ///     判断当前进程是否经由 dotnet host 启动（散包调试形态）。
    ///     dotnet.exe / dotnet 是 host 本体名，apphost 启动时进程名与产品 exe 一致。
    /// </summary>
    private static bool IsDotNetHost(string processPath)
    {
        var fileName = Path.GetFileNameWithoutExtension(processPath);
        return string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase);
    }
}
