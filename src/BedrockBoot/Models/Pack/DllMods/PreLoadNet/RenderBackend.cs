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

using System.IO;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Models.Pack.DllMods.PreLoadNet;

public class RenderBackend
{
    public const string VKD3D_URL = "https://github.com/HansKristian-Work/vkd3d-proton";
    public const string Owner = "HansKristian-Work";
    public const string Repo = "vkd3d-proton";

    /// <summary>Release 资产命名：vkd3d-proton-{版本}.tar.zst（包内 x64/ 为 64 位组件）</summary>
    public const string VkdxAssetTemplate = "vkd3d-proton-{0}.tar.zst";

    public static string BinDirectory => Path.Combine(PathsList.RenderBackendPath, "bin");
    public static string D3D12DLL => Path.Combine(BinDirectory, "d3d12.dll");
    public static string D3D12DLL_CORE => Path.Combine(BinDirectory, "d3d12core.dll");
    public static bool IsInstalled() => File.Exists(D3D12DLL) && File.Exists(D3D12DLL_CORE);

    /// <summary>已安装组件的版本记录文件（内容为 Release Tag，如 v3.2）</summary>
    public static string VersionFile => Path.Combine(PathsList.RenderBackendPath, "version.json");

    public static string GetAssetUrl(string tag) =>
        $"{VKD3D_URL}/releases/download/{tag}/{string.Format(VkdxAssetTemplate, tag.TrimStart('v'))}";
}