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
using System.Threading.Tasks;
using BedrockBoot.Standard.Interface;

namespace BedrockBoot.Models.Translate;

internal static class McimSummaryPrefetch
{
    internal static Task PrefetchNextPageAsync(ISearch search, string keyword, int currentPage, int totalPages,
        int pageSize, Action<string>? log = null) =>
        currentPage >= totalPages
            ? Task.CompletedTask
            : PrefetchPageAsync(search, keyword, currentPage + 1, pageSize, log);

    // CurseForgeSearch.SearchPageAsync 会调用 McimSummaryTranslator.StartSearch 预热 Shared 缓存，
    // 之后真正翻到该页时直接命中同一批翻译任务。
    internal static async Task PrefetchPageAsync(ISearch search, string keyword, int page, int pageSize,
        Action<string>? log = null)
    {
        try
        {
            await search.SearchPageAsync(keyword, page, pageSize).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            (log ?? Console.WriteLine)($"[MCIM] CurseForge 第 {page} 页翻译预加载失败：{ex.Message}");
        }
    }
}
