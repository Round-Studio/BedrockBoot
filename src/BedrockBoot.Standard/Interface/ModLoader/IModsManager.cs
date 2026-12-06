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

using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;

namespace BedrockBoot.Standard.Interface.ModLoader;

public interface IModsManager
{
    public void Init(VersionConfig instance);
    public Action? OnRefresh { get; set; }
    public bool IsModCanEnable { get; set; }
    public List<ModItemInfo> GetAllMods();
    public Task AddMod();
    public void Remove(ModItemInfo info);
    public void SetEnable(ModItemInfo info);
}

public class ModItemInfo
{
    public string? ModName { get; set; }
    public string? ModDescription { get; set; }
    public string? ModPath { get; set; }
    public string? Version { get; set; }
    public Type? ModLoaderType { get; set; }
    public ModType ModInjectType { get; set; }
    public int InjectDelay { get; set; } = 5000;
    public bool IsEnabled { get; set; } = true;

    /// <summary>模组条目图标（本地路径或 avares URI）；null 时 UI 用默认字形。</summary>
    public string? IconUri { get; set; }
}