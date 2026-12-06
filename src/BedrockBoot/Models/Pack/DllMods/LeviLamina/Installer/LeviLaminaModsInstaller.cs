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
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;

public class LeviLaminaModsInstaller
{
    private readonly LeviModEntry _entry;
    private readonly LeviModVersion _version;
    private readonly string _label;

    /// <summary>安装进度（0-100）。任务项路径直接消费 int。</summary>
    public IProgress<int>? Progress { get; set; }

    public LeviLaminaModsInstaller(LeviModEntry entry, LeviModVersion version, string label)
    {
        _entry = entry;
        _version = version;
        _label = label;
    }

    /// <summary>
    ///     按 entry + 版本对象安装（下载页路径）：走任务列表安装项（TaskInstallLeviModItem），
    ///     不再占用 DialogHost。
    /// </summary>
    public async Task Install(string savePath)
    {
        Views.TaskItem.TaskInstallLeviModItem.Install(
            savePath,
            BuildInstallString(),
            _version?.ManifestUrl,
            _entry?.Name ?? _entry?.Id ?? "");
    }

    /// <summary>
    ///     按 entry + 目标版本号安装（模组更新路径）：不弹对话框，进度走 <see cref="Progress" />。
    ///     installString 不携带 #label —— LipClient 会自动挑 client 变体，与安装页一致。
    /// </summary>
    public async Task UpdateAsync(string instanceRootPath, string? targetVersion = null)
    {
        var version = string.IsNullOrEmpty(targetVersion) ? _version?.Version : targetVersion;
        if (string.IsNullOrEmpty(version))
            throw new Exception("缺少目标版本号");

        var client = new LipClient(instanceRootPath) { ManifestUrl = _version?.ManifestUrl };
        client.ProgressChanged += (_, p) => Progress?.Report(p);

        await client.InstallAsync($"{_entry?.Id}@{version}");
    }

    // 变体标签即 tooth 标签：client / client_lua / client_quickjs…；空标签（如 LeviLamina 本体）不带 # 后缀
    private string BuildInstallString()
    {
        var id = _entry?.Id ?? "";
        var version = _version?.Version ?? "";

        return string.IsNullOrEmpty(_label)
            ? $"{id}@{version}"
            : $"{id}#{_label}@{version}";
    }
}
