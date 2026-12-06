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
using System.Collections.Concurrent;
using System.Collections.Generic;
using BedrockBoot.Localization;

namespace BedrockBoot.Service.Protocol;

/// <summary>
///     协议清单里需要写进系统的文案（注册表描述等）。
/// </summary>
/// <remarks>
///     这些文案在 <see cref="BedrockbootUrlProtocol.WakeUp" /> 阶段就要用到，
///     那时 Avalonia 与语言服务都还没启动，因此不能走 <see cref="Localizer" />，
///     只能按"已配置语言 → 回退链"直接读内置语言文件。
///     读一次发一次 XML 解析太浪费（<see cref="Description" /> 会被注册表写入点反复取用），
///     这里按语言缓存已解析的键值表。
/// </remarks>
internal static class UrlSchemeText
{
    /// <summary>已解析的语言文件，按语言代码缓存；<c>null</c> 表示该语言没有对应文件。</summary>
    private static readonly ConcurrentDictionary<string, Dictionary<string, string>?> CultureCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     按当前配置的语言查一条文案；整条回退链都没有时返回 <paramref name="fallback" />。
    /// </summary>
    /// <param name="key">语言文件里的键名</param>
    /// <param name="fallback">缺失时的兜底文本（保持与旧版本写入注册表的内容一致）</param>
    internal static string Describe(string key, string fallback)
    {
        try
        {
            var options = LocalizationContext.Current.Options;
            var culture = Core.Global.GlobalModel.Config?.Data?.Language;
            if (string.IsNullOrWhiteSpace(culture))
                culture = options.BaselineCulture;

            foreach (var candidate in options.ResolveChain(culture))
            {
                var strings = CultureCache.GetOrAdd(candidate, BuiltinStrings.Load);
                if (strings is not null && strings.TryGetValue(key, out var value) &&
                    !string.IsNullOrWhiteSpace(value))
                    return value;
            }

            LocalizationLog.Warn($"协议描述 {key} 在 {culture} 及其回退链上都没有译文，退回兜底文本");
        }
        catch (Exception ex)
        {
            // 注册协议属于启动关键路径，缺一条翻译绝不能把启动流程带崩
            Console.WriteLine($@"读取协议描述文案失败（{key}）: {ex.Message}");
        }

        return fallback;
    }
}
