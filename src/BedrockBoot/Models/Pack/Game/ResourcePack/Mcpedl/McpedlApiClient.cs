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
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;

namespace BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;

/// <summary>Public, anonymous MCPEDL GET API. No scraping, authentication, download, or installation side effects.</summary>
public sealed class McpedlApiClient
{
    private const int ApiPageSize = 20;
    private const int CacheCapacity = 128;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private readonly Dictionary<string, CachedValue> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<object?>> _inflight = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _requests = new(4, 4);
    private readonly HttpClient _http;
    private sealed record CachedValue(object? Value, DateTimeOffset ExpiresAt);

    public static McpedlApiClient Shared { get; } = new();

    public McpedlApiClient() : this(CreateHttpClient()) { }

    /// <summary>The supplied HttpClient remains caller-owned; useful for transport/schema tests.</summary>
    public McpedlApiClient(HttpClient httpClient) => _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    public async Task<McpedlSearchPage> SearchAsync(string keyword, int page, int pageSize,
        int? typeId = null, string? sort = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page), "Pages start at 1.");
        if (pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");
        if (typeId is <= 0) throw new ArgumentOutOfRangeException(nameof(typeId));
        var query = string.Join(" ", (keyword ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (query.Length > 120) query = query[..120];
        sort = string.IsNullOrWhiteSpace(sort) ? null : sort.Trim();
        var offset = (long)(page - 1) * pageSize;
        if (offset > int.MaxValue - pageSize) throw new ArgumentOutOfRangeException(nameof(page));
        var firstApiPage = (int)(offset / ApiPageSize) + 1;
        var first = await SearchApiPageAsync(query, firstApiPage, typeId, sort, cancellationToken).ConfigureAwait(false);
        var projects = new List<McpedlProject>(pageSize);
        var total = first.Total;
        if (offset < total)
        {
            projects.AddRange(first.Results.Skip((int)(offset % ApiPageSize)).Take(pageSize));
            var lastApiPage = (int)((Math.Min(offset + pageSize, total) - 1) / ApiPageSize) + 1;
            for (var apiPage = firstApiPage + 1; apiPage <= lastApiPage; apiPage++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var next = await SearchApiPageAsync(query, apiPage, typeId, sort, cancellationToken).ConfigureAwait(false);
                // The live index can change between GETs. Report the newest count without pretending it is a snapshot.
                total = next.Total;
                projects.AddRange(next.Results.Take(pageSize - projects.Count));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new McpedlSearchPage
        {
            Results = projects.AsReadOnly(),
            Total = total,
            Page = page,
            PageSize = pageSize,
            PageCount = (int)(((long)total + pageSize - 1) / pageSize)
        };
    }

    public async Task<McpedlProject?> GetProjectAsync(string slug, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!McpedlUrlHelper.TryGetSlug(slug, false, out var normalizedSlug))
            throw new ArgumentException("A valid MCPEDL slug or project URL is required.", nameof(slug));
        var path = "route/slug/" + Uri.EscapeDataString(normalizedSlug);
        return (McpedlProject?)await GetCachedAsync(path,
            async token => await FetchAsync(path, root => McpedlJson.Detail(root), true, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<McpedlJson.ApiPage> SearchApiPageAsync(string keyword, int page, int? typeId, string? sort,
        CancellationToken cancellationToken)
    {
        var path = "search/advanced?q=" + Uri.EscapeDataString(keyword) + "&page=" + page.ToString(CultureInfo.InvariantCulture);
        if (typeId.HasValue) path += "&type_id=" + typeId.Value.ToString(CultureInfo.InvariantCulture);
        if (sort != null) path += "&sort=" + Uri.EscapeDataString(sort);
        return (McpedlJson.ApiPage)(await GetCachedAsync(path,
            async token => await FetchAsync(path, root => McpedlJson.Search(root, page), false, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<object?> GetCachedAsync(string key, Func<CancellationToken, Task<object?>> load,
        CancellationToken cancellationToken)
    {
        Task<object?> task;
        TaskCompletionSource<object?>? owner = null;
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var expired in _cache.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToArray())
                _cache.Remove(expired);
            if (_cache.TryGetValue(key, out var hit)) return hit.Value;
            if (!_inflight.TryGetValue(key, out task!))
            {
                if (_inflight.Count >= CacheCapacity)
                    throw new InvalidOperationException("Too many pending MCPEDL API requests.");
                owner = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
                task = owner.Task;
                // Observe background failures even if all waiting callers have canceled.
                _ = task.ContinueWith(failed => { _ = failed.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                _inflight.Add(key, task);
            }
        }
        if (owner != null) _ = PopulateAsync(key, load, owner);
        // Cancel only this waiter; canceling one UI request must not poison another request sharing its GET.
        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task PopulateAsync(string key, Func<CancellationToken, Task<object?>> load,
        TaskCompletionSource<object?> completion)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var value = await load(timeout.Token).ConfigureAwait(false);
            lock (_gate)
            {
                // Negative results and failures are not cached. Expired download URLs are never served stale.
                if (value != null)
                {
                    if (_cache.Count >= CacheCapacity)
                        _cache.Remove(_cache.MinBy(pair => pair.Value.ExpiresAt).Key);
                    _cache[key] = new CachedValue(value, DateTimeOffset.UtcNow + CacheLifetime);
                }
                _inflight.Remove(key);
                completion.TrySetResult(value);
            }
        }
        catch (OperationCanceledException ex)
        {
            CompleteFailure(key, completion, new TimeoutException("The MCPEDL API request timed out after 30 seconds.", ex));
        }
        catch (Exception ex)
        {
            CompleteFailure(key, completion, ex);
        }
    }

    private void CompleteFailure(string key, TaskCompletionSource<object?> completion, Exception error)
    {
        lock (_gate)
        {
            _inflight.Remove(key);
            completion.TrySetException(error);
        }
    }

    private async Task<object?> FetchAsync(string path, Func<JsonElement, object> parse, bool allowNotFound,
        CancellationToken cancellationToken)
    {
        await _requests.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("https://api.mcpedl.com/api/" + path));
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    request.Headers.UserAgent.ParseAdd("BedrockBoot/Mcpedl");
                    using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                    if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound) return null;
                    if (attempt == 0 && IsTransient(response.StatusCode))
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    const int maximumJsonBytes = 8 * 1024 * 1024;
                    if (response.Content.Headers.ContentLength > maximumJsonBytes)
                        throw new JsonException("MCPEDL API response exceeds the 8 MiB JSON limit.");
                    await response.Content.LoadIntoBufferAsync(maximumJsonBytes, cancellationToken).ConfigureAwait(false);
                    var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                    using var document = JsonDocument.Parse(bytes);
                    return parse(document.RootElement);
                }
                catch (HttpRequestException error) when (attempt == 0 &&
                    (error.StatusCode is null || IsTransient(error.StatusCode.Value)))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(400), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _requests.Release();
        }
    }

    private static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or
        HttpStatusCode.TooManyRequests || (int)status >= 500;

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 4
        };
        return new HttpClient(LauncherHttp.Apply(handler)) { Timeout = TimeSpan.FromSeconds(30) };
    }
}
