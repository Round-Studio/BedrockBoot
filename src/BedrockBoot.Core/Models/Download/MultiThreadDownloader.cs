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

    /// <summary>
    ///     初始化
    /// </summary>
    /// <param name="maxConcurrency">最大连接数（自适应爬升的上限，实际并发从 2 条起步按需翻倍）</param>
    /// <param name="bufferSize">每次读写操作的缓冲区大小</param>
    /// <param name="defaultTimeoutSeconds">默认的单个 HTTP 请求超时时间（秒）默认为 20 秒</param>
    public MultiThreadDownloader(int maxConcurrency = 4, int bufferSize = 81920, int defaultTimeoutSeconds = 20)
    {
        _maxConcurrency = Math.Clamp(maxConcurrency, 1, 32);
        _bufferSize = Math.Clamp(bufferSize, 16 * 1024, 1024 * 1024);

        _handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            MaxConnectionsPerServer = _maxConcurrency * 2,
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        };

        _httpClient = new HttpClient(LauncherHttp.Apply(_handler));
        _defaultTimeout = TimeSpan.FromSeconds(defaultTimeoutSeconds);
        // HttpClient.Timeout 覆盖整个响应体读取，大文件慢速网络必然超时。
        // 这里设为无限，短请求（如获取文件信息）单独用 CancellationTokenSource 控制超时。
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;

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
        // 获取文件信息是短请求，单独限制超时，避免 HttpClient 无限超时导致挂起
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_defaultTimeout);
        var cancellationToken = timeoutCts.Token;

        try
        {
            using var headRequest = new HttpRequestMessage(HttpMethod.Head, uri);
            using var headResponse = await _httpClient.SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (headResponse.IsSuccessStatusCode)
            {
                var contentLength = headResponse.Content.Headers.ContentLength ?? -1;
                var supportsRange = headResponse.Headers.AcceptRanges?.ToString()
                    .Equals("bytes", StringComparison.OrdinalIgnoreCase) == true;
                return (contentLength, supportsRange);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"HEAD 请求失败: {ex.Message}");
        }

        try
        {
            using var getRequest = new HttpRequestMessage(HttpMethod.Get, uri);
            getRequest.Headers.Range = new RangeHeaderValue(0, 1);
            using var getResponse = await _httpClient.SendAsync(getRequest, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (getResponse.IsSuccessStatusCode)
            {
                var contentRange = getResponse.Content.Headers.ContentRange;
                var supportsRange = contentRange != null && contentRange.HasLength;
                var contentLength = contentRange?.Length ?? getResponse.Content.Headers.ContentLength ?? -1;
                return (contentLength, supportsRange);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"带 Range 的 GET 请求失败: {ex.Message}");
        }

        try
        {
            using var fullRequest = new HttpRequestMessage(HttpMethod.Get, uri);
            using var fullResponse = await _httpClient.SendAsync(fullRequest, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (fullResponse.IsSuccessStatusCode)
            {
                var contentLength = fullResponse.Content.Headers.ContentLength ?? -1;
                return (contentLength, false);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"完整 GET 请求失败: {ex.Message}");
        }

        return (-1, false);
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
    public async Task<bool> DownloadAsync(string url, string filePath, IProgress<DownloadProgress> progress = null,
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
                await DownloadAsStreamAsync(uri, filePath, progress, cancellationToken);
            }

            Console.WriteLine($@"文件已成功下载并保存到: {filePath}");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Console.WriteLine(@"下载已被取消");
            return false;
        }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException ||
                                               (ex.InnerException == null && ex.CancellationToken == default))
        {
            throw new Exception($"下载失败: 请求超时 (超过 {_defaultTimeout.TotalSeconds} 秒)");
        }
        catch (HttpRequestException ex)
        {
            throw new Exception($"下载失败: 网络请求错误{ex.Message}");
        }
        catch (Exception ex)
        {
            throw new Exception($"下载过程中发生未预期的错误: {ex}");
        }
    }

    private async Task DownloadSinglePartAsync(Uri uri, string filePath, long fileSize,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        using var response =
            await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        // 同样先写 .part，长度校验通过后再原子替换，避免留下半个文件
        var partPath = filePath + ".part";
        TryDelete(partPath);

        using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var fileStream =
            new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, _bufferSize, true);

        var buffer = new byte[_bufferSize];
        int bytesRead;
        long totalBytesRead = 0;
        var lastReportTime = DateTimeOffset.UtcNow;

        void ReportProgressIfNeeded()
        {
            var shouldReport = DateTimeOffset.UtcNow - lastReportTime >= ProgressReportInterval;
            if (shouldReport)
            {
                lastReportTime = DateTimeOffset.UtcNow;
                progress?.Report(new DownloadProgress
                {
                    TotalBytes = fileSize,
                    DownloadedBytes = totalBytesRead
                });
            }
        }

        try
        {
            while ((bytesRead = await responseStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                totalBytesRead += bytesRead;
                ReportProgressIfNeeded();
            }

            fileStream.Flush();

            if (fileSize > 0 && totalBytesRead != fileSize)
                throw new RangeNotHonoredException(
                    $"下载长度不符（收到 {totalBytesRead}，应为 {fileSize}），已丢弃不完整文件");

            fileStream.Close();
            File.Move(partPath, filePath, true);
        }
        catch
        {
            fileStream.Close();
            TryDelete(partPath);
            throw;
        }

        progress?.Report(new DownloadProgress
        {
            TotalBytes = fileSize,
            DownloadedBytes = totalBytesRead
        });
    }

    private async Task DownloadAsStreamAsync(Uri uri, string filePath, IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response =
            await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var partPath = filePath + ".part";
        TryDelete(partPath);

        using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var fileStream =
            new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, _bufferSize, true);

        var buffer = new byte[_bufferSize];
        int bytesRead;
        long totalBytesRead = 0;
        var lastReportTime = DateTimeOffset.UtcNow;

        void ReportProgressIfNeeded()
        {
            var shouldReport = DateTimeOffset.UtcNow - lastReportTime >= ProgressReportInterval;
            if (shouldReport)
            {
                lastReportTime = DateTimeOffset.UtcNow;
                progress?.Report(new DownloadProgress
                {
                    TotalBytes = -1,
                    DownloadedBytes = totalBytesRead
                });
            }
        }

        try
        {
            while ((bytesRead = await responseStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                totalBytesRead += bytesRead;
                ReportProgressIfNeeded();
            }

            fileStream.Flush();
            fileStream.Close();
            File.Move(partPath, filePath, true);
        }
        catch
        {
            fileStream.Close();
            TryDelete(partPath);
            throw;
        }

        progress?.Report(new DownloadProgress
        {
            TotalBytes = -1,
            DownloadedBytes = totalBytesRead
        });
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
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        };

        var client = new HttpClient(LauncherHttp.Apply(handler))
        {
            // 分段下载耗时取决于分段大小与网速，超时交由 CancellationToken 控制
            Timeout = Timeout.InfiniteTimeSpan
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (compatible; ImprovedMultiThreadDownloader/1.0)");

        if (_additionalHeaders != null)
            foreach (var header in _additionalHeaders)
                client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);

        return client;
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
