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
using BedrockBoot.Service.Protocol.Routes;

namespace BedrockBoot.Service.Protocol;

/// <summary>
///     bedrockboot:// 协议路由的统一注册点。
///     新增路由时在此追加即可，无须改动 <see cref="BedrockbootUrlProtocol"/>。
/// </summary>
public static class ProtocolRoutes
{
    /// <summary>
    ///     注册所有内置协议路由（幂等，重复注册覆盖同名路由）
    /// </summary>
    public static void RegisterAll()
    {
        RegisterRange(new IProtocolRoute[]
        {
            new AboutProtocolRoute(),
            new InstallProtocolRoute()
        });
    }

    private static void RegisterRange(IEnumerable<IProtocolRoute> routes)
    {
        ProtocolRouteRegistry.Instance.RegisterRange(routes);
    }
}
