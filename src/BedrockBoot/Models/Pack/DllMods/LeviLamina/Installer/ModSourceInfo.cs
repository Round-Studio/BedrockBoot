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
using System.Text.Json.Serialization;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;

/// <summary>模组更新状态。由检查流程标记，UI 与后续更新管线据此分派。</summary>
public enum ModUpdateState
{
    /// <summary>有可用更新。</summary>
    HasUpdate,

    /// <summary>已是最新版本。</summary>
    UpToDate,

    /// <summary>未匹配到远端来源（无法检查更新）。</summary>
    NoMatch,

    /// <summary>匹配到多个远端来源，等待用户选择。</summary>
    Ambiguous,

    /// <summary>检查过程出错（网络/解析失败等）。</summary>
    Error
}

/// <summary>
///     写入模组目录 <c>.bb/source.json</c> 的来源标记。
///     记录"这个本地模组对应 levimc.org 上的哪个包"，后续更新检查直接读它，不再重新匹配。
/// </summary>
public class ModSourceInfo
{
    /// <summary>levimc.org 的模组 id（tooth 地址，形如 github.com/LiteLDev/Arke）。</summary>
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    /// <summary>远端展示名（索引里的 name）。</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>匹配时的本地模组名（manifest.json 的 name），用于人工核对。</summary>
    [JsonPropertyName("localName")] public string LocalName { get; set; } = string.Empty;

    /// <summary>本地模组版本（manifest.json 的 version）。</summary>
    [JsonPropertyName("localVersion")] public string LocalVersion { get; set; } = string.Empty;

    /// <summary>写入时间（UTC）。</summary>
    [JsonPropertyName("matchedAt")] public DateTime MatchedAt { get; set; } = DateTime.UtcNow;

    /// <summary>写入时的远端最新版本号；仅作记录，检查更新时以详情接口实时返回为准。</summary>
    [JsonPropertyName("remoteVersion")] public string? RemoteVersion { get; set; }

    [JsonPropertyName("description")] public string? Description { get; set; }

    [JsonPropertyName("url")] public string? Url { get; set; }

    /// <summary>远端 logo 地址；图标缺失时按它重新拉取。</summary>
    [JsonPropertyName("iconUrl")] public string? IconUrl { get; set; }
}

/// <summary>一个本地模组的完整更新检查结果。</summary>
public class ModUpdateInfo
{
    public ModUpdateInfo(LocalManifest manifest, string modFolder)
    {
        Manifest = manifest;
        ModFolder = modFolder;
        LocalVersion = manifest?.Version ?? string.Empty;
    }

    /// <summary>本地模组清单（manifest.json）。</summary>
    public LocalManifest Manifest { get; }

    /// <summary>本地模组目录（ll.mods 下的一层文件夹）。</summary>
    public string ModFolder { get; }

    /// <summary>更新状态标记。</summary>
    public ModUpdateState State { get; set; } = ModUpdateState.NoMatch;

    /// <summary>匹配到的来源（唯一匹配或用户选择后写入）。</summary>
    public LeviModEntry? Matched { get; set; }

    /// <summary>多个候选（State = Ambiguous 时供用户挑选）。</summary>
    public List<LeviModEntry>? Candidates { get; set; }

    /// <summary>远端最新版本号。</summary>
    public string? RemoteVersion { get; set; }

    /// <summary>本地版本（manifest.json 的 version）。更新成功后由更新任务回写。</summary>
    public string LocalVersion { get; set; } = string.Empty;

    /// <summary>本地显示名（manifest.json 的 name）。</summary>
    public string LocalName => Manifest?.Name ?? string.Empty;

    /// <summary>错误信息（State = Error 时）。</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    ///     远端版本与当前实例已装的 LeviLamina 不兼容（全部候选版本均要求更高/不同的 LL）。
    ///     此时不应提示用户更新——装上无法启动；UI 据此展示"无兼容更新"而非错误。
    /// </summary>
    public bool IsRemoteIncompatible { get; set; }

    /// <summary>版本比较结果是否构成升级（远端 > 本地）。</summary>
    public bool HasNewerRemote =>
        State == ModUpdateState.HasUpdate;

    /// <summary>UI 确认框里是否勾选更新；默认有更新即勾选。</summary>
    public bool IsSelectedForUpdate { get; set; } = true;
}
