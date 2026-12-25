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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Standard.Interface.ModLoader;

namespace BedrockBoot.Models.Pack.DllMods;

public class LoadersManager
{
    public sealed class LoaderEntry
    {
        public required string Key { get; init; }
        public required Func<IModsLoader> Create { get; init; }
        public required Func<string, bool> AbleToInstall { get; init; }
        /// <summary>异步版可安装性探测：UI 链路用这个，避免版本库未缓存时同步网络调用卡住调用线程。</summary>
        public required Func<string, Task<bool>> AbleToInstallAsync { get; init; }
    }

    public static readonly List<LoaderEntry> AllLoaders =
    [
        new()
        {
            Key = "preload.net",
            Create = () => new Loaders.PreLoadNet(),
            AbleToInstall = Loaders.PreLoadNet.IsAbleInstallModLoader,
            // PreLoadNet 未覆写异步探测，用本地实现（恒 false）
            AbleToInstallAsync = _ => Task.FromResult(false)
        },
        new()
        {
            Key = "levilamina",
            Create = () => new Loaders.LeviLamina(),
            AbleToInstall = Loaders.LeviLamina.IsAbleInstallModLoader,
            AbleToInstallAsync = Loaders.LeviLamina.IsAbleInstallModLoaderAsync
        }
    ];
}
