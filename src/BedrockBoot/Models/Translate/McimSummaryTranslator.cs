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
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack.CurseForge;

namespace BedrockBoot.Models.Translate;

internal static class McimSummaryTranslator
{
    private const string CurseForgeUrl = "https://mod.mcimirror.top/translate/curseforge";
    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

    private static readonly HttpClient Client = new(LauncherHttp.CreateHandler())
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static readonly SemaphoreSlim SearchSlots = new(4);
    private static readonly McimSummaryCache SearchCache = new();

    internal static bool IsAutoTranslationEnabled =>
        CanTranslate(LanguageService.Current.Culture, Core.Global.GlobalModel.Config.Data.AutoTranslateCurseForgeSummaries);

    private static bool CanTranslate(string culture, bool enabled) => enabled && culture == "zh_CN";

    public static void StartSearch(IEnumerable<CurseForgeResponse.ModData> mods) =>
        StartAutomatic(mods, retryIndividually: true);

    public static void Start(IEnumerable<CurseForgeResponse.ModData> mods) =>
        StartAutomatic(mods, retryIndividually: true);

    private static void StartAutomatic(IEnumerable<CurseForgeResponse.ModData> mods, bool retryIndividually) =>
        Start(mods, LanguageService.Current.Culture, Client, cache: McimSummaryCache.Shared,
            retryIndividually: retryIndividually, enabled: Core.Global.GlobalModel.Config.Data.AutoTranslateCurseForgeSummaries);

    internal static Task<string?> GetSearchTranslation(int id, string summary, HttpClient client,
        McimSummaryCache? cache = null) =>
        (cache ?? SearchCache).GetOrAdd(id, summary, () => FetchSearchTranslationAsync(id, summary, client));

    private static async Task<string?> FetchSearchTranslationAsync(int id, string summary, HttpClient client)
    {
        await SearchSlots.WaitAsync().ConfigureAwait(false);
        try
        {
            var reason = "未知错误";
            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                try
                {
                    using var response = await client.GetAsync($"{CurseForgeUrl}/{id}").ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        var entry = await response.Content.ReadFromJsonAsync<Translation>().ConfigureAwait(false);
                        return Match(entry == null ? [] : [entry], id, summary, Console.WriteLine);
                    }

                    reason = $"HTTP {(int)response.StatusCode} ({response.StatusCode})";
                    if (!IsRetryable(response.StatusCode)) break;
                }
                catch (JsonException ex)
                {
                    reason = $"{ex.GetType().Name}: {ex.Message}";
                    break;
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                                           or NotSupportedException or System.IO.IOException)
                {
                    reason = ex is OperationCanceledException ? "请求超时或取消" : $"{ex.GetType().Name}: {ex.Message}";
                }

                if (attempt < MaxAttempts) await Task.Delay(RetryDelay).ConfigureAwait(false);
            }

            Console.WriteLine($"[MCIM] CurseForge 简介翻译失败，modId={id}，{reason}，保留原文");
            return null;
        }
        finally
        {
            SearchSlots.Release();
        }
    }

    internal static void Start(IEnumerable<CurseForgeResponse.ModData> mods, string culture, HttpClient client,
        Action<string>? log = null, McimSummaryCache? cache = null, bool retryIndividually = false,
        bool enabled = true)
    {
        if (!CanTranslate(culture, enabled))
        {
            // Cached search results may still reference a translation from an earlier visit.
            foreach (var mod in mods) mod.SummaryTranslation = null;
            return;
        }

        log ??= Console.WriteLine;
        cache ??= new McimSummaryCache();
        var ids = new HashSet<int>();
        var batch = new TaskCompletionSource<Translation[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var mod in mods)
        {
            if (mod.Id <= 0 || string.IsNullOrWhiteSpace(mod.Summary)) continue;
            mod.SummaryTranslation = cache.GetOrAdd(mod.Id, mod.Summary, () =>
            {
                ids.Add(mod.Id);
                return MatchAsync(batch.Task, mod.Id, mod.Summary, log, retryIndividually ? client : null);
            });
        }
        if (ids.Count > 0) _ = CompleteBatchAsync();

        async Task CompleteBatchAsync()
        {
            try
            {
                batch.SetResult(await FetchAsync(client, ids.ToArray(), log, retryIndividually).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                batch.SetException(ex);
            }
        }
    }

    private static async Task<string?> MatchAsync(Task<Translation[]?> batch, int id, string summary,
        Action<string> log, HttpClient? fallbackClient)
    {
        var results = await batch.ConfigureAwait(false);
        var text = results == null ? null : Match(results, id, summary, fallbackClient == null ? log : null);
        if (text != null || fallbackClient == null) return text;

        // This task already owns the cache reservation. Re-entering GetOrAdd would await itself.
        return await FetchSearchTranslationAsync(id, summary, fallbackClient).ConfigureAwait(false);
    }

    private static string? Match(Translation[] results, int id, string summary, Action<string>? log)
    {
        var matches = results.Where(t => t?.ModId == id);
        var current = matches.Where(t => t.Original == summary);
        var text = current.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.Translated))?.Translated;
        if (text != null) return text;

        var reason = !matches.Any() ? "未找到译文" : !current.Any() ? "简介原文已变更" : "译文为空";
        log?.Invoke($"[MCIM] CurseForge 简介翻译失败，modId={id}，{reason}，保留原文");
        return null;
    }

    private sealed record Translation(int ModId, string? Original, string? Translated);

    private static bool IsRetryable(HttpStatusCode status) =>
        (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;

    private static async Task<Translation[]?> FetchAsync(HttpClient client, int[] modids, Action<string> log,
        bool retryIndividually)
    {
        var reason = "未知错误";
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                using var response = await client.PostAsJsonAsync(CurseForgeUrl, new { modids }).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var results = await response.Content.ReadFromJsonAsync<Translation[]>().ConfigureAwait(false);
                    if (results != null) return results;
                    reason = "响应为 null";
                }
                else
                {
                    reason = $"HTTP {(int)response.StatusCode} ({response.StatusCode})";
                    if (!IsRetryable(response.StatusCode)) break;
                }
            }
            catch (JsonException ex)
            {
                reason = $"{ex.GetType().Name}: {ex.Message}";
                break;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                                       or NotSupportedException or System.IO.IOException)
            {
                reason = ex is OperationCanceledException ? "请求超时或取消" : $"{ex.GetType().Name}: {ex.Message}";
            }

            if (attempt < MaxAttempts) await Task.Delay(RetryDelay).ConfigureAwait(false);
        }

        log($"[MCIM] CurseForge 简介批量翻译失败，modids=[{string.Join(",", modids)}]，{reason}，" +
            $"{(retryIndividually ? "改为逐条查询" : "保留原文")}");
        return null;
    }
}
