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
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using BedrockBoot.Core.Models.Download.Legacy;
using BedrockBoot.Core.Models.Download.Scheduling;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Core.Models.Download;

/// <summary>
///     多线程下载入口。服务器支持 Range 时交给 <see cref="DownloadScheduler" /> 做分块调度与自适应并发，
///     否则退回单线程 / 流式下载。
/// </summary>
public class MultiThreadDownloader : IDisposable
{
    private static readonly TimeSpan ProgressReportInterval = TimeSpan.FromMilliseconds(1000);
    private readonly int _bufferSize;
    private readonly TimeSpan _defaultTimeout;
    private readonly SocketsHttpHandler _handler;
    private readonly HttpClient _httpClient;
    private readonly int _maxConcurrency;
    private Dictionary<string, string>? _additionalHeaders;
    private readonly Func<Uri, bool>? _requestUriValidator;

    /// <summary>
    ///     初始化
    /// </summary>
    /// <param name="maxConcurrency">最大连接数（自适应爬升的上限，实际并发从 2 条起步按需翻倍）</param>
    /// <param name="bufferSize">每次读写操作的缓冲区大小</param>
    /// <param name="defaultTimeoutSeconds">默认的单个 HTTP 请求超时时间（秒）默认为 20 秒</param>
    /// <param name="requestUriValidator">可选的请求地址校验；启用时会在每次请求及重定向前检查地址</param>
    public MultiThreadDownloader(int maxConcurrency = 4, int bufferSize = 81920, int defaultTimeoutSeconds = 20,
        Func<Uri, bool>? requestUriValidator = null)
    {
        _requestUriValidator = requestUriValidator;
        _maxConcurrency = Math.Clamp(maxConcurrency, 1, 32);
        _bufferSize = Math.Clamp(bufferSize, 16 * 1024, 1024 * 1024);

        _handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            MaxConnectionsPerServer = _maxConcurrency * 2,
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = _requestUriValidator == null,
            MaxAutomaticRedirections = 5
        };

        _httpClient = new HttpClient(CreateHandler(_handler));
        _defaultTimeout = TimeSpan.FromSeconds(defaultTimeoutSeconds);
        // 所有请求都使用 ResponseHeadersRead。响应体单独按每次读取的空闲时间限制。
        _httpClient.Timeout = _defaultTimeout;

        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (compatible; ImprovedMultiThreadDownloader/1.0)");
    }

    public Dictionary<string, string>? AdditionalHeaders
    {
        get => _additionalHeaders;
        set
        {
            _additionalHeaders = value;
            if (_additionalHeaders != null)
                foreach (var header in _additionalHeaders)
                    _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    /// <summary>
    ///     是否使用旧版固定分片下载。null（默认）跟随设置页的开关；
    ///     显式赋值可用于单个任务强制指定，也便于测试两条路径。
    /// </summary>
    public bool? UseStaticChunkDownloading { get; set; }

    /// <summary>对声明支持 Range 但实际拒绝分段请求的节点，可为单个任务关闭分片和断点续传。</summary>
    public bool EnableRangeDownloading { get; set; } = true;

    private bool ShouldUseStaticChunking()
    {
        if (UseStaticChunkDownloading.HasValue) return UseStaticChunkDownloading.Value;
        return BedrockBoot.Core.Global.GlobalModel.Config?.Data?.IsUseStaticChunkDownload ?? false;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _handler.Dispose();
    }

    private async Task<(long fileSize, bool supportsRange)> GetFileInfoAsync(Uri uri,
        CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(_defaultTimeout);
        // 部分镜像拒绝 HEAD 或忽略 Range。所有探测共用预算，取消或代理认证失败立即退出。
        for (var attempt = 0; attempt < 3; attempt++)
        {
            budget.Token.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(attempt == 0 ? HttpMethod.Head : HttpMethod.Get, uri);
            if (attempt == 1 && EnableRangeDownloading) request.Headers.Range = new RangeHeaderValue(0, 1);

            try
            {
                using var response = await DownloadHttp.SendAsync(_httpClient, request, budget.Token);
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == HttpStatusCode.ProxyAuthenticationRequired || attempt == 2)
                        response.EnsureSuccessStatusCode();
                    continue;
                }

                var headers = response.Content.Headers;
                if (attempt == 1 && response.StatusCode == HttpStatusCode.PartialContent)
                {
                    if (headers.ContentRange is { From: 0, Length: > 0 } range)
                        return (range.Length.Value, true);
                    continue;
                }

                var supportsRange = attempt == 0 && response.Headers.AcceptRanges.Contains("bytes",
                    StringComparer.OrdinalIgnoreCase);
                return (headers.ContentLength ?? -1, supportsRange);
            }
            catch (HttpRequestException ex) when (attempt < 2 &&
                                                  ex.StatusCode != HttpStatusCode.ProxyAuthenticationRequired)
            {
                Console.WriteLine($@"文件信息请求失败: {ex.Message}");
            }
        }

        return (-1, false);
    }

    /// <summary>按实际下载策略读取首段，确保测速与下载使用相同的代理、请求头和分片策略。</summary>
    public async Task<(int BytesRead, TimeSpan ReadTime, TimeSpan Latency)> ProbeGameSourceAsync(
        string url, CancellationToken token)
    {
        const int sampleSize = 1024 * 1024;
        var uri = new Uri(url);
        var (size, supportsRange) = await GetFileInfoAsync(uri, token).ConfigureAwait(false);
        var useRange = EnableRangeDownloading && supportsRange && size > AdaptiveDownloadOptions.SmallFileBypassBytes;
        using var partClient = useRange ? CreatePartHttpClient() : null;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (useRange) request.Headers.Range = new RangeHeaderValue(0, sampleSize - 1);

        // 延迟只统计实际下载 GET 到收到响应头，排除前面的文件信息探测。
        var requestStart = Stopwatch.GetTimestamp();
        using var response = await DownloadHttp.SendAsync(partClient ?? _httpClient, request, token)
            .ConfigureAwait(false);
        var latency = Stopwatch.GetElapsedTime(requestStart);
        response.EnsureSuccessStatusCode();
        var headers = response.Content.Headers;
        var type = headers.ContentType?.MediaType;
        if (type?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true || type == "application/json")
            throw new InvalidDataException("下载源返回了文本而非安装包");

        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = headers.ContentRange;
            if (!useRange || range?.Unit != "bytes" || range.From != 0 || range.To != sampleSize - 1 ||
                range.Length != size || headers.ContentLength is long length && length != sampleSize)
                throw new InvalidDataException("下载源返回了无效的分片范围");
        }
        else if (response.StatusCode != HttpStatusCode.OK ||
                 size > 0 && headers.ContentLength is long total && total != size)
            throw new InvalidDataException("下载源返回的文件大小异常");

        var expected = size > 0 ? size : headers.ContentLength;
        var limit = (int)Math.Min(expected ?? sampleSize, sampleSize);
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[8192];
        var received = 0;
        var readStart = Stopwatch.GetTimestamp();
        while (received < limit)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - received)), token)
                .ConfigureAwait(false);
            if (count == 0) break;
            received += count;
        }
        var readTime = Stopwatch.GetElapsedTime(readStart);
        if (received == 0 || expected.HasValue && received < limit)
            throw new InvalidDataException("下载源返回的数据不完整");
        return (received, readTime, latency);
    }

    /// <summary>
    ///     下载文件
    /// </summary>
    /// <param name="url">要下载的文件的 URL</param>
    /// <param name="filePath">保存文件的本地路径</param>
    /// <param name="progress">用于报告下载进度的回调</param>
    /// <param name="cancellationToken">用于取消操作的令牌</param>
    /// <returns>如果下载成功则返回 true，否则返回 false</returns>
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(HttpClient))]
    public async Task<bool> DownloadAsync(string url, string filePath, IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new Exception("错误: URL 不能为空或空白");

        if (string.IsNullOrWhiteSpace(filePath)) throw new Exception("错误: 文件路径不能为空或空白");

        Uri uri;
        try
        {
            uri = new Uri(url);
        }
        catch (UriFormatException ex)
        {
            throw new Exception($"错误: URL 格式无效{ex.Message}");
        }

        try
        {
            var (fileSize, supportsRange) = await GetFileInfoAsync(uri, cancellationToken);
            supportsRange &= EnableRangeDownloading;

            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory)) Directory.CreateDirectory(directory);

            if (fileSize > 0 && supportsRange)
            {
                if (fileSize <= AdaptiveDownloadOptions.SmallFileBypassBytes)
                {
                    Console.WriteLine($@"文件较小 ({fileSize} bytes)，单连接下载...");
                    await DownloadSinglePartAsync(uri, filePath, fileSize, progress, cancellationToken);
                }
                else
                {
                    var useStatic = ShouldUseStaticChunking();
                    Console.WriteLine(useStatic
                        ? $@"服务器支持断点续传且文件大小已知 ({fileSize} bytes)，使用旧版固定分片下载..."
                        : $@"服务器支持断点续传且文件大小已知 ({fileSize} bytes)，使用自适应多连接下载...");
                    try
                    {
                        if (useStatic)
                            await StaticChunkDownloader.RunAsync(uri, filePath, fileSize, _maxConcurrency, _bufferSize,
                                CreatePartHttpClient, progress, cancellationToken);
                        else
                            await DownloadScheduler.RunAsync(uri, filePath, fileSize, _maxConcurrency, _bufferSize,
                                CreatePartHttpClient, progress, cancellationToken);
                    }
                    catch (RangeNotHonoredException ex)
                    {
                        // 有些镜像（例如 gh-proxy 系代理）会声称支持 Range，实际却忽略 Range。
                        // 多线程结果必然损坏 —— 必须回退单线程，临时文件已由调度器清理。
                        Console.WriteLine($@"多线程下载不可用（{ex.Message}），回退单线程下载...");
                        progress?.Report(new DownloadProgress { TotalBytes = fileSize });
                        await DownloadSinglePartAsync(uri, filePath, fileSize, progress, cancellationToken);
                    }
                }
            }
            else if (fileSize > 0 && !supportsRange)
            {
                Console.WriteLine($@"文件大小已知 ({fileSize} bytes) 但服务器不支持断点续传，使用单线程下载...");
                await DownloadSinglePartAsync(uri, filePath, fileSize, progress, cancellationToken);
            }
            else
            {
                Console.WriteLine(@"无法获取文件大小或服务器不支持必要的功能，使用流式单线程下载 (无法显示进度百分比)...");
                await DownloadSinglePartAsync(uri, filePath, -1, progress, cancellationToken);
            }

            Console.WriteLine($@"文件已成功下载并保存到: {filePath}");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.WriteLine(@"下载已被取消");
            return false;
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException("下载请求超时", ex);
        }
    }

    private async Task DownloadSinglePartAsync(Uri uri, string filePath, long fileSize,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        const int maxRetries = 3;
        var partPath = filePath + ".part";
        var buffer = new byte[_bufferSize];
        var lastReportTime = DateTimeOffset.UtcNow;
        var expected = fileSize;
        long received = 0;
        EntityTagHeaderValue? validator = null;

        try
        {
            using (var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None,
                       _bufferSize, true))
            {
                for (var attempt = 0; ; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        await TransferAsync(output);
                        break;
                    }
                    catch (Exception ex) when (attempt < maxRetries && DownloadHttp.IsTransient(ex))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Console.WriteLine($"单线程下载中断（已接收 {received} 字节），第 {attempt + 1}/{maxRetries} 次重试：{ex.Message}");
                        await Task.Delay(250 << attempt, cancellationToken);
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partPath, filePath, true);
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }

        ReportProgress();

        void ReportProgress() => progress?.Report(new DownloadProgress
        {
            TotalBytes = expected,
            DownloadedBytes = received
        });

        async Task TransferAsync(FileStream output)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            // HEAD 未声明 Accept-Ranges 的节点也可能支持续传。只凭长度无法确定是同一份文件。
            var resume = EnableRangeDownloading && received > 0 && received < expected && validator != null;
            if (resume)
            {
                request.Headers.Range = new RangeHeaderValue(received, null);
                request.Headers.IfRange = new RangeConditionHeaderValue(validator!);
            }

            using var response = await DownloadHttp.SendAsync(_httpClient, request, cancellationToken);
            var headers = response.Content.Headers;
            if (resume && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                validator = null;
                throw new HttpRequestException("服务器拒绝续传范围，将重新下载");
            }
            response.EnsureSuccessStatusCode();

            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = headers.ContentRange;
                if (!resume || range?.Unit != "bytes" || range.From != received || range.To != expected - 1 ||
                    range.Length != expected || headers.ContentLength is long length && length != expected - received ||
                    !validator!.Equals(response.Headers.ETag))
                {
                    validator = null;
                    throw new HttpRequestException("续传响应的文件标识或范围不匹配，将重新下载");
                }
            }
            else
            {
                // If-Range 不匹配或服务器忽略 Range 时，200 是完整文件，不能拼到旧内容后面。
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new HttpRequestException($"下载响应状态异常：{response.StatusCode}", null, response.StatusCode);
                if (received > 0)
                {
                    output.SetLength(0);
                    output.Position = 0;
                    received = 0;
                }
                expected = fileSize > 0 ? fileSize : headers.ContentLength ?? -1;
                validator = response.Headers.ETag is { IsWeak: false } tag && headers.ContentLength == expected
                    ? tag : null;
            }

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new DownloadReader(stream, cancellationToken);
            int count;
            while ((count = await reader.ReadAsync(buffer)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                received += count;
                if (DateTimeOffset.UtcNow - lastReportTime < ProgressReportInterval) continue;
                lastReportTime = DateTimeOffset.UtcNow;
                ReportProgress();
            }

            if (expected > 0 && received < expected)
                throw new HttpRequestException($"下载连接提前结束（收到 {received} 字节，应为 {expected} 字节）");
            if (expected > 0 && received > expected)
                throw new RangeNotHonoredException($"下载长度不符（收到 {received} 字节，应为 {expected} 字节）");
        }
    }

    /// <summary>
    ///     为单个连接创建 HttpClient：每条连接独占一个连接池（MaxConnectionsPerServer = 1），
    ///     连接跨分块复用，避免每块都重新握手。
    /// </summary>
    private HttpClient CreatePartHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            MaxConnectionsPerServer = 1,
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = _requestUriValidator == null,
            MaxAutomaticRedirections = 5
        };

        var client = new HttpClient(CreateHandler(handler))
        {
            Timeout = _defaultTimeout
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (compatible; ImprovedMultiThreadDownloader/1.0)");

        if (_additionalHeaders != null)
            foreach (var header in _additionalHeaders)
                client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);

        return client;
    }

    private HttpMessageHandler CreateHandler(SocketsHttpHandler handler)
    {
        var transport = LauncherHttp.Apply(handler);
        return _requestUriValidator == null
            ? transport
            : new ValidatedDownloadHandler(transport, _requestUriValidator);
    }

    /// <summary>删除文件并忽略错误（用于清理损坏/临时产物）。</summary>
    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"删除文件失败 {path}: {ex.Message}");
        }
    }
}
