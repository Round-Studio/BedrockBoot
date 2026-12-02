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
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using BedrockBoot.Models.Helper;

namespace BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;

/// <summary>
///     LeviLamina 模组来源图标拉取：与搜索页（LeviLaminaModSearch → ImageLoader.LoadImageBrushAsync）
///     同一条加载链路 —— URL 清理（levimc 的 logo 常带尾逗号/空白）、内存缓存、磁盘缓存、宽度解码。
///     拉到的字节落到模组目录 <c>.bb/icon.png</c> 供模组列表离线显示；
///     来源地址同时记录在 source.json 的 iconUrl 字段里。
/// </summary>
public static class LeviModIconFetcher
{
    public static string GetIconPath(string modFolder) =>
        Path.Combine(modFolder, ".bb", "icon.png");

    /// <summary>
    ///     拉取 <paramref name="entry" /> 的 logo 存到 <paramref name="modFolder" />/.bb/icon.png。
    ///     图标文件已存在且可解码时跳过（重装/更新重建目录后自然重新拉取）。
    /// </summary>
    public static async Task<bool> FetchAsync(LeviModEntry? entry, string modFolder)
    {
        var logo = entry?.Logo;
        if (string.IsNullOrWhiteSpace(logo) || string.IsNullOrEmpty(modFolder)) return false;

        var iconPath = GetIconPath(modFolder);

        try
        {
            var dir = Path.GetDirectoryName(iconPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(iconPath))
            {
                try
                {
                    using var stream = File.OpenRead(iconPath);
                    new Bitmap(stream);
                    return true; // 已有可用图标，跳过
                }
                catch
                {
                    // 文件损坏则重拉
                }
            }

            // 与搜索页一致：LoadImageBrushAsync 内部处理 URL 清理/缓存/UA，
            // 返回的 Bitmap 同时写一份到模组目录，模组列表离线也能显示
            var bitmap = await ImageLoader.Shared.LoadImageBrushAsync(logo, true, 96);
            if (bitmap == null) return false;

            await using (var ms = new MemoryStream())
            {
                bitmap.Save(ms);
                await File.WriteAllBytesAsync(iconPath, ms.ToArray());
            }

            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"拉取模组图标失败 ({entry?.Id}): {ex.Message}");
            return false;
        }
    }
}
