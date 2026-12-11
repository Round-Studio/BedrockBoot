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

using System.Collections.Generic;

namespace BedrockBoot.Service.Protocol;

/// <summary>
///     一个 URL 协议头（app://）的清单描述。
///     每个协议头一个实现，由 <see cref="UrlSchemeRegistry"/> 按清单执行注册/卸载；
///     所有协议头共享同一路由表（<see cref="ProtocolRouteRegistry"/>）与单实例宿主。
/// </summary>
public interface IUrlScheme
{
    /// <summary>协议头名（浏览器中表现为 scheme://），同时也是注册表 ProgId 名</summary>
    string Scheme { get; }

    /// <summary>注册表命令行开关，shell 激活时以此参数拉起本程序（如 "-bedrockboot"）</summary>
    string CliSwitch { get; }

    /// <summary>兼容旧版本注册表残留的其他开关（不会被写入，仅启动参数识别用）</summary>
    IReadOnlyList<string> LegacyCliSwitches { get; }

    /// <summary>注册表描述文本（协议默认值与 Capabilities 的显示名），随界面语言变化</summary>
    string Description { get; }

    /// <summary>
    ///     默认应用清单（RegisteredApplications）里的条目名。
    ///     必须与语言无关：条目名一旦跟着 <see cref="Description" /> 变化，
    ///     用户每换一次语言就会在系统里多留一条指向同一 Capabilities 的残留项。
    /// </summary>
    string RegistryName { get; }

    /// <summary>
    ///     Windows 10/11 默认应用关联的 Capabilities 子键路径。
    ///     各协议头必须独立（共用会互相覆盖 URLAssociations）。
    /// </summary>
    string CapabilitiesPath { get; }

    /// <summary>是否启用（对应 ConfigEntry 的开关字段）</summary>
    bool IsEnabled { get; }
}
