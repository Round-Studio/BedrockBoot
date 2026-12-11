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

namespace BedrockBoot.Service.Protocol.Schemes;

/// <summary>
///     LeviLauncher 兼容协议头清单：levilauncher://
///     路由与 bedrockboot:// 共享同一张表，仅注册独立、开关独立。
/// </summary>
public class LeviLauncherScheme : IUrlScheme
{
    public string Scheme => "levilauncher";

    public string CliSwitch => "-levilauncher";

    public IReadOnlyList<string> LegacyCliSwitches { get; } = new[]
    {
        "-bedrockboot" // 兼容改名前注册表残留的 command（曾以 -bedrockboot "%1" 写入 levilauncher 键）
    };

    public string Description => UrlSchemeText.Describe("Protocol.LeviLauncher.Description",
        "BedrockBoot - Minecraft 基岩版启动器 (LeviLauncher 兼容)");

    public string RegistryName => "BedrockBoot.LeviLauncher";

    public string CapabilitiesPath => @"Software\RoundStudio\BedrockBoot\LeviLauncherCapabilities";

    public bool IsEnabled => Core.Global.GlobalModel.Config.Data.IsLeviLauncherProtocolEnabled;
}
