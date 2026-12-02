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
using System.Linq;
using System.Threading.Tasks;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;
using Round.SDK.Entity;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;

/// <summary>
///     模组安装/更新落地后的收尾：按 manifest.json 反查 ll.mods 下的落点目录，
///     写入来源标记 <c>.bb/source.json</c>（安装时就绑定，之后检查更新不再重复匹配）
///     并拉取来源图标 <c>.bb/icon.png</c>。任何一步失败都静默，不影响安装结果。
/// </summary>
public static class LeviModInstallFinalizer
{
    /// <summary>
    ///     按 tooth id 反查刚安装的模组目录并完成绑定。更新场景传 <paramref name="installedVersion" />
    ///     刷新 source.json 的 localVersion；新安装场景传 null 用详情里的最新版本。
    /// </summary>
    public static async Task FinalizeAsync(string instanceRootPath, string toothId, string? installedVersion)
    {
        try
        {
            if (string.IsNullOrEmpty(toothId) || string.IsNullOrEmpty(instanceRootPath)) return;

            var llModsFolder = Path.Combine(instanceRootPath, "config", "BedrockBoot2", "levilamina", "ll.mods");
            if (!Directory.Exists(llModsFolder)) return;

            var detail = await LeviModsSource.GetModDetailAsync(toothId);
            if (detail == null || string.IsNullOrEmpty(detail.Name)) return;

            var entry = new LeviModEntry
            {
                Id = detail.Id,
                Name = detail.Name,
                Description = detail.Description,
                Url = detail.Url,
                Logo = detail.Logo
            };

            foreach (var folder in Directory.GetDirectories(llModsFolder))
            {
                var manifestFile = Path.Combine(folder, "manifest.json");
                if (!File.Exists(manifestFile)) continue;

                try
                {
                    var manifest = new ConfigEntity<LocalManifest>(manifestFile, false).Data;
                    if (manifest?.Name != detail.Name) continue;

                    // 命中落点：写来源标记（版本号取本地清单，更新后清单已是新版本）
                    await LeviLaminaModsUpdater.WriteSourceJsonAsync(folder, manifest, entry, installedVersion);
                    _ = LeviModIconFetcher.FetchAsync(entry, folder);
                    return;
                }
                catch
                {
                    // 单个目录的清单读不出来不影响其它目录
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"安装收尾（来源绑定/图标）失败: {ex.Message}");
        }
    }
}
