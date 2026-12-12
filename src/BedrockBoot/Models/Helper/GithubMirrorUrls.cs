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
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using BedrockBoot.Core.Models.Download.Github;

namespace BedrockBoot.Models.Helper;

/// <summary>
///     通过与文件下载相同的公开地址规则展开 GitHub 镜像，供版本号、更新日志和图片请求使用。
/// </summary>
public static class GithubMirrorUrls
{
    /// <summary>
    ///     版本信息和图片与文件下载共用地址校验、模板展开和源顺序。
    /// </summary>
    public static IReadOnlyList<string> Expand(string url, IReadOnlyList<string>? extraPrefixes = null) =>
        GithubSourceResolver.Resolve(url, GithubSourceResolver.Mode, extraPrefixes)
            .Select(source => source.Url.AbsoluteUri).ToArray();

    /// <summary>
    ///     按镜像优先级读取原始地址的纯文本，返回第一个通过 <paramref name="isValid" /> 的正文。
    ///     <para>
    ///     每个源单独限时：GitHub 直连被墙时往往是干等而不是报错，共用一份预算会让后面的
    ///     镜像没有机会出手。内容不合格（加速源把错误页当 200 返回）也继续换源。
    ///     </para>
    /// </summary>
    /// <param name="url">GitHub 原始地址</param>
    /// <param name="label">日志里的用途名，例如「README」「版本号」</param>
    /// <param name="totalTimeout">整条镜像链的总预算</param>
    /// <param name="perRequestTimeout">单个源的预算</param>
    /// <param name="isValid">正文校验；为空表示只要非空就算可用</param>
    /// <param name="cancellationToken">取消当前请求及剩余候选地址</param>
    /// <param name="extraPrefixes">调用方提供的附加镜像模板</param>
    public static async Task<string?> TryGetTextAsync(string url, string label, TimeSpan totalTimeout,
        TimeSpan perRequestTimeout, Func<string, bool>? isValid = null,
        CancellationToken cancellationToken = default, IReadOnlyList<string>? extraPrefixes = null)
    {
        if (LauncherHttp.HasInvalidConfiguration) return null;
        var sources = GithubSourceResolver.Resolve(url, GithubSourceResolver.Mode, extraPrefixes);
        var timer = Stopwatch.StartNew();
        using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        total.CancelAfter(totalTimeout);

        using var client = new HttpClient(LauncherHttp.CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "BedrockBoot");

        foreach (var source in sources)
        {
            if (total.IsCancellationRequested)
            {
                Console.WriteLine($@"{label}获取超出总预算（{totalTimeout.TotalSeconds:F0} 秒），放弃剩余源");
                return null;
            }

            var budget = perRequestTimeout;
            if (!source.IsOfficial && sources[^1].IsOfficial)
            {
                // 镜像优先时为最后的官方源留出时间。快速失败的镜像不耗掉其他源的机会。
                var remaining = totalTimeout - timer.Elapsed - perRequestTimeout;
                if (remaining <= TimeSpan.Zero) continue;
                if (remaining < budget) budget = remaining;
            }

            using var request = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
            request.CancelAfter(budget);

            try
            {
                using var response = await client.GetAsync(source.Url, request.Token);
                if (response.StatusCode == HttpStatusCode.ProxyAuthenticationRequired) return null;
                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($@"{label}地址不可用（{source.Id}）：HTTP {(int)response.StatusCode}");
                    continue;
                }

                var text = await response.Content.ReadAsStringAsync(request.Token);
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (isValid == null || isValid(text)) return text;
            }
            catch (OperationCanceledException) when (total.IsCancellationRequested)
            {
                Console.WriteLine($@"{label}获取超出总预算（{totalTimeout.TotalSeconds:F0} 秒），放弃剩余源");
                return null;
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine($@"{label}地址超时（{budget.TotalSeconds:F0} 秒），换下一个源：{source.Id}");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.ProxyAuthenticationRequired)
            {
                return null;
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($@"{label}地址请求失败（{source.Id}）：{ex.Message}");
            }
        }

        return null;
    }
}
