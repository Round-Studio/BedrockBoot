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
///     BedrockBoot 官方协议头清单：bedrockboot://
/// </summary>
public class BedrockbootScheme : IUrlScheme
{
    public string Scheme => "bedrockboot";

    public string CliSwitch => "-bedrockboot";

    public IReadOnlyList<string> LegacyCliSwitches { get; } = new[]
    {
        "-shell" // 更早版本的注册表开关残留
    };

    public string Description =>
        UrlSchemeText.Describe("Protocol.Bedrockboot.Description", "BedrockBoot - Minecraft 基岩版启动器");

    public string RegistryName => "BedrockBoot";

    public string CapabilitiesPath => @"Software\RoundStudio\BedrockBoot\Capabilities";

    public bool IsEnabled => Core.Global.GlobalModel.Config.Data.IsUrlProtocolEnabled;
}
