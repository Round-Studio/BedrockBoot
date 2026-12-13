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

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Core.Models.Download.Github;

/// <summary>一个下载任务独占探测队列，进程内只共享各类资源的近期传输结果。</summary>
internal sealed class GithubSourceSelector
{
    private static readonly TimeSpan OfficialHeadStart = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
    private const int ProbeConcurrency = 3;
    private const int MaxMirrors = 3;
    private const int SampleSize = 64 * 1024;

    private sealed record Health(DateTimeOffset? Success, DateTimeOffset? Cooldown);
    private static readonly ConcurrentDictionary<(string, GithubResourceKind), Health> History = new();

    private static (string, GithubResourceKind) Key(GithubCandidate source) =>
        (source.Url.Authority, source.Kind);

    private static bool Cooling(GithubCandidate source) =>
        History.TryGetValue(Key(source), out var state) && state.Cooldown > DateTimeOffset.UtcNow;

    private static DateTimeOffset? LastSuccess(GithubCandidate source) =>
        History.TryGetValue(Key(source), out var state) && state.Success > DateTimeOffset.UtcNow.AddMinutes(-30)
            ? state.Success : null;

    public static void Succeeded(GithubCandidate source)
    {
        if (source.Kind != GithubResourceKind.Original)
            History[Key(source)] = new Health(DateTimeOffset.UtcNow, null);
    }

    private readonly List<Exception> _failures = new();

    public void Failed(GithubCandidate source, Exception error)
    {
        // 单个文件缺失、限流、校验失败不代表整个节点不可用。
        if (source.Kind != GithubResourceKind.Original && DownloadHttp.IsTransient(error))
            History[Key(source)] = new Health(null, DateTimeOffset.UtcNow.AddMinutes(5));

        var reason = error is HttpRequestException { StatusCode: { } status }
            ? $"HTTP {(int)status}" : error.Message;
        _failures.Add(new HttpRequestException($"{source.Id}: {reason}", error));
    }

    public AggregateException AllFailed(string message) => new(message, _failures);

    public async IAsyncEnumerable<GithubCandidate> SelectAsync(IReadOnlyList<GithubCandidate> candidates,
        GithubDownloadMode mode, [EnumeratorCancellation] CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var official = candidates.Single(s => s.IsOfficial);
        if (candidates.Count == 1)
        {
            yield return official;
            yield break;
        }

        // 同一供应商的备用域名排在其他供应商之后。失败记录只降权，不永久禁用。
        var providers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ranked = candidates.Where(s => !s.IsOfficial)
            .OrderBy(Cooling).ThenByDescending(LastSuccess)
            .Select(s => (Source: s, Duplicate: !providers.Add(s.Provider)))
            .OrderBy(entry => Cooling(entry.Source)).ThenBy(entry => entry.Duplicate)
            .Select(entry => entry.Source);
        var mirrors = new Queue<GithubCandidate>(ranked);
        var active = new List<Task<Probe>>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var client = new HttpClient(LauncherHttp.CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BedrockBoot");
        var attempts = 0;
        Task<Probe>? officialProbe = null;
        var officialLast = mode == GithubDownloadMode.MirrorFirst || Cooling(official);

        try
        {
            if (!officialLast)
            {
                if (LastSuccess(official) != null)
                {
                    yield return official;
                }
                else
                {
                    officialProbe = ProbeAsync(client, official, stop.Token);
                    active.Add(officialProbe);
                    await Task.WhenAny(officialProbe, Task.Delay(OfficialHeadStart, stop.Token)).ConfigureAwait(false);
                }
            }

            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (attempts >= MaxMirrors && (officialProbe == null || !active.Contains(officialProbe))) break;

                // 首选源已经可用时不要再向第三方发请求。其余探测可以在正式下载期间完成。
                if (!active.Any(t => t.IsCompleted))
                {
                    while (active.Count < ProbeConcurrency && attempts < MaxMirrors && mirrors.TryDequeue(out var next))
                    {
                        if (LastSuccess(next) != null)
                        {
                            attempts++;
                            yield return next;
                            token.ThrowIfCancellationRequested();
                        }
                        else active.Add(ProbeAsync(client, next, stop.Token));
                    }
                }
                if (active.Count == 0) break;

                var ready = await Task.WhenAny(active).ConfigureAwait(false);
                active.Remove(ready);
                var result = await ready.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (result.Error is { } error)
                {
                    if (error is HttpRequestException { StatusCode: HttpStatusCode.ProxyAuthenticationRequired })
                        throw error;
                    Failed(result.Source, error);
                    continue;
                }

                if (!result.Source.IsOfficial)
                {
                    if (attempts >= MaxMirrors) continue;
                    attempts++;
                }
                yield return result.Source;
            }

            if (officialLast) yield return official;
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(active).ConfigureAwait(false);
        }
    }

    private sealed record Probe(GithubCandidate Source, Exception? Error);

    private static async Task<Probe> ProbeAsync(HttpClient client, GithubCandidate source, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            // HEAD 经常被镜像禁用，直接读取小段内容。即使 Range 被忽略也不会缓冲完整文件。
            using var request = new HttpRequestMessage(HttpMethod.Get, source.Url);
            request.Headers.Range = new RangeHeaderValue(0, SampleSize - 1);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.RequestedRangeNotSatisfiable or HttpStatusCode.MethodNotAllowed)
                return new Probe(source, null); // 交给下载器尝试普通 GET
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.PartialContent &&
                response.Content.Headers.ContentRange is not { From: 0, To: >= 0 and < SampleSize })
                throw new InvalidDataException("Content-Range 不匹配");

            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[512];
            var count = await stream.ReadAtLeastAsync(buffer, 32, throwOnEndOfStream: false,
                cancellationToken: timeout.Token).ConfigureAwait(false);
            if (count == 0 || LooksLikeErrorPage(source, buffer.AsSpan(0, count)))
                throw new InvalidDataException("下载源返回空内容或 HTML 错误页");
            return new Probe(source, null);
        }
        catch (OperationCanceledException ex)
        {
            return new Probe(source, new TimeoutException("探测超时", ex));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
        {
            return new Probe(source, ex);
        }
    }

    internal static bool LooksLikeErrorPage(GithubCandidate source, ReadOnlySpan<byte> bytes)
    {
        if (source.Kind == GithubResourceKind.Original || source.Url.AbsolutePath.EndsWith(".html",
                StringComparison.OrdinalIgnoreCase)) return false;
        var prefix = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        return prefix.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) ||
               prefix.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }
}
