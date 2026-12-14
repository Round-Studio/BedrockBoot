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

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Core.Models.Download.Legacy;

/// <summary>
///     旧版多线程下载（保留作为可选路径）。
///     按连接数把文件平均切分，每段写独立临时文件，全部完成后顺序合并。
///     保留它的原因是：自适应调度依赖"连接可随时增减、区间可切分"，
///     个别站点对此不友好时，用户可以切回这套行为完全确定的老逻辑。
/// </summary>
internal static class StaticChunkDownloader
{
    public static async Task RunAsync(Uri uri, string filePath, long fileSize, int concurrency,
        int bufferSize, Func<HttpClient> clientFactory, IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        Console.WriteLine($@"[下载] 旧版固定分片：使用 {concurrency} 个分段 (文件大小: {fileSize} bytes)");

        var tempDir = PathsList.TempPath;
        if (!Directory.Exists(tempDir)) Directory.CreateDirectory(tempDir);

        var guid = Guid.NewGuid().ToString("N");
        var tempFilePrefix = Path.Combine(tempDir, $"dl_{guid}_part");

        var parts = CalculateParts(fileSize, concurrency);
        var tempFiles = new string[parts.Count];
        var downloadInfos = new PartDownloadInfo[parts.Count];
        var tasks = new List<Task>();

        var progressManager = new ProgressManager(fileSize, progress);
        using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var monitorTask = MonitorDownloadProgress(downloadInfos, monitorCts.Token);

        try
        {
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var index = i;
                var tempFilePath = $"{tempFilePrefix}{index}.tmp";
                tempFiles[index] = tempFilePath;

                var downloadInfo = new PartDownloadInfo
                {
                    PartIndex = index,
                    Start = part.Start,
                    End = part.End,
                    Downloaded = 0,
                    LastActivity = DateTime.UtcNow
                };
                downloadInfos[index] = downloadInfo;

                tasks.Add(Task.Run(() => DownloadPartWithRetryAsync(uri, part.Start, part.End, tempFilePath,
                    index, downloadInfo, progressManager, bufferSize, clientFactory, cancellationToken),
                    cancellationToken));
            }

            var progressTask = progressManager.StartReportingAsync(cancellationToken);

            // 老逻辑的屏障：所有分段都下完才开始合并，快的分段只能等慢的
            await Task.WhenAll(tasks);

            progressManager.StopReporting();
            await progressTask;

            monitorCts.Cancel();
            try
            {
                await monitorTask;
            }
            catch
            {
                // 忽略取消异常
            }

            await MergeTempFilesAsync(tempFiles, parts.Select(p => p.End - p.Start + 1).ToArray(), fileSize,
                filePath, bufferSize, cancellationToken);

            progressManager.ReportFinalProgress();
        }
        catch
        {
            progressManager.StopReporting();
            monitorCts.Cancel();
            CleanupTempFiles(tempFiles);
            throw;
        }
        finally
        {
            CleanupTempFiles(tempFiles);
        }
    }

    private static List<(long Start, long End)> CalculateParts(long fileSize, int parts)
    {
        var result = new List<(long Start, long End)>();
        var partSize = fileSize / parts;
        var remainder = fileSize % parts;

        long currentStart = 0;
        for (var i = 0; i < parts; i++)
        {
            var currentPartSize = partSize + (i < remainder ? 1 : 0);
            var currentEnd = currentStart + currentPartSize - 1;

            if (currentEnd >= fileSize) currentEnd = fileSize - 1;
            if (i == parts - 1) currentEnd = fileSize - 1;

            result.Add((currentStart, currentEnd));
            currentStart = currentEnd + 1;
        }

        return result;
    }

    private static async Task DownloadPartWithRetryAsync(Uri uri, long start, long end, string tempFilePath,
        int partIndex, PartDownloadInfo downloadInfo, ProgressManager progressManager, int bufferSize,
        Func<HttpClient> clientFactory, CancellationToken cancellationToken, int maxRetries = 3)
    {
        for (var retry = 0; retry <= maxRetries; retry++)
            try
            {
                await DownloadPartAsync(uri, start, end, tempFilePath, partIndex, downloadInfo, progressManager,
                    bufferSize, clientFactory, cancellationToken);
                return;
            }
            // 服务器不按 Range 返回属于协议级问题，重试没有意义：直接向上抛，由上层回退单线程
            catch (RangeNotHonoredException)
            {
                throw;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (retry < maxRetries && DownloadHttp.IsTransient(ex))
            {
                Console.WriteLine($@"[下载] 分段 {partIndex} 下载失败，第 {retry + 1} 次重试: {ex.Message}");

                progressManager.Subtract(downloadInfo.Downloaded);
                downloadInfo.Downloaded = 0;
                downloadInfo.LastActivity = DateTime.UtcNow;

                await Task.Delay(1000 * (int)Math.Pow(2, retry), cancellationToken);

                // 旧逻辑不做段内续传：删掉重下
                if (File.Exists(tempFilePath))
                    try
                    {
                        File.Delete(tempFilePath);
                    }
                    catch
                    {
                        // 忽略
                    }
            }

        throw new Exception($"分段 {partIndex} 下载失败，已达到最大重试次数");
    }

    private static async Task DownloadPartAsync(Uri uri, long start, long end, string tempFilePath,
        int partIndex, PartDownloadInfo downloadInfo, ProgressManager progressManager, int bufferSize,
        Func<HttpClient> clientFactory, CancellationToken cancellationToken)
    {
        using var partHttpClient = clientFactory();

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Range = new RangeHeaderValue(start, end);

        using var response = await DownloadHttp.SendAsync(partHttpClient, request, cancellationToken);
        DownloadHttp.EnsureRangeResponse(response);

        // 分段必须由服务器以 206 + 匹配的 Content-Range 回应；返回 200（整份）会让合并结果必坏
        if (response.StatusCode != HttpStatusCode.PartialContent)
            throw new RangeNotHonoredException(
                $"服务器未按 Range 返回分段 {partIndex}（HTTP {(int)response.StatusCode}）");

        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange == null || contentRange.From != start || contentRange.To != end)
            throw new RangeNotHonoredException(
                $"分段 {partIndex} 的 Content-Range 不符（请求 {start}-{end}，返回 {contentRange?.ToString() ?? "空"}）");

        using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new DownloadReader(responseStream, cancellationToken);
        using var fileStream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write, FileShare.None,
            bufferSize, FileOptions.Asynchronous);

        var buffer = new byte[bufferSize];
        int bytesRead;
        long partDownloaded = 0;

        var stopwatch = Stopwatch.StartNew();
        long lastSpeedCheckBytes = 0;
        var lastSpeedCheckTime = DateTime.UtcNow;

        while ((bytesRead = await reader.ReadAsync(buffer)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);

            partDownloaded += bytesRead;
            downloadInfo.Downloaded = partDownloaded;
            downloadInfo.LastActivity = DateTime.UtcNow;
            progressManager.Add(bytesRead);
            // 编号从 1 起，与控制台「线程N 进度: ...」日志对应
            progressManager.SetThreadProgress(partIndex + 1, partDownloaded, end - start + 1);

            var now = DateTime.UtcNow;
            if ((now - lastSpeedCheckTime).TotalSeconds >= 5)
            {
                var speed = (partDownloaded - lastSpeedCheckBytes) / (now - lastSpeedCheckTime).TotalSeconds;
                lastSpeedCheckBytes = partDownloaded;
                lastSpeedCheckTime = now;

                if (speed < 1024 && partDownloaded < (end - start + 1) * 0.9)
                    Console.WriteLine($@"[下载] 分段 {partIndex} 下载速度较慢: {speed:F2} B/s");
            }
        }

        var expectedBytes = end - start + 1;
        if (partDownloaded != expectedBytes)
            throw new RangeNotHonoredException(
                $"分段 {partIndex} 长度不符（收到 {partDownloaded}，应为 {expectedBytes}）");

        Console.WriteLine(
            $@"[下载] 分段 {partIndex} 完成: {partDownloaded} bytes, 耗时: {stopwatch.Elapsed.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture)}s");
    }

    private static async Task MonitorDownloadProgress(PartDownloadInfo[] downloadInfos,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
            try
            {
                await Task.Delay(10000, cancellationToken);

                var now = DateTime.UtcNow;
                var stalled = downloadInfos
                    .Where(info => info != null)
                    .Where(info => (now - info.LastActivity).TotalSeconds > 30)
                    .Where(info => info.Downloaded < info.End - info.Start + 1)
                    .ToList();

                foreach (var info in stalled)
                    Console.WriteLine(
                        $@"[下载] 警告: 分段 {info.PartIndex} 停滞，已下载 {info.Downloaded}/{info.End - info.Start + 1} bytes");
            }
            catch (TaskCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"监控任务出错: {ex.Message}");
            }
    }

    private static async Task MergeTempFilesAsync(string[] tempFiles, long[] expectedPartSizes, long expectedFileSize,
        string outputPath, int bufferSize, CancellationToken cancellationToken)
    {
        await Task.Delay(1000, cancellationToken);

        // 缺失任何分段都会产出损坏文件，必须显式报错而不是静默跳过
        var missingFiles = tempFiles.Where(f => !File.Exists(f)).ToArray();
        if (missingFiles.Length > 0)
            throw new FileNotFoundException(
                $"合并临时文件失败: 缺失 {missingFiles.Length} 个分段文件: {string.Join(", ", missingFiles)}");

        for (var i = 0; i < tempFiles.Length; i++)
        {
            var actual = new FileInfo(tempFiles[i]).Length;
            var expected = i < expectedPartSizes.Length ? expectedPartSizes[i] : -1;
            if (expected >= 0 && actual != expected)
                throw new RangeNotHonoredException(
                    $"分段 {i} 长度不符（{actual}，应为 {expected}），拒绝合并损坏文件");
        }

        var partPath = outputPath + ".part";
        TryDelete(partPath);

        var largeBufferSize = Math.Max(bufferSize * 4, 64 * 1024);

        try
        {
            using (var outputStream = new BufferedStream(
                       new FileStream(partPath, FileMode.Create, FileAccess.Write,
                           FileShare.None, largeBufferSize, FileOptions.WriteThrough | FileOptions.Asynchronous),
                       largeBufferSize * 2))
            {
                foreach (var tempFile in tempFiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    using var inputStream = new BufferedStream(
                        new FileStream(tempFile, FileMode.Open,
                            FileAccess.Read, FileShare.Read, largeBufferSize,
                            FileOptions.SequentialScan | FileOptions.Asynchronous),
                        largeBufferSize * 2);

                    var buffer = new byte[largeBufferSize];
                    int bytesRead;
                    while ((bytesRead = await inputStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                        await outputStream.WriteAsync(buffer, 0, bytesRead, cancellationToken);
                }

                await outputStream.FlushAsync(cancellationToken);
            }

            var mergedSize = new FileInfo(partPath).Length;
            if (expectedFileSize > 0 && mergedSize != expectedFileSize)
                throw new RangeNotHonoredException(
                    $"合并结果长度不符（{mergedSize}，应为 {expectedFileSize}），已丢弃损坏文件");

            File.Move(partPath, outputPath, true);
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    private static void CleanupTempFiles(string[] tempFiles)
    {
        foreach (var tempFile in tempFiles)
        {
            if (string.IsNullOrEmpty(tempFile) || !File.Exists(tempFile)) continue;
            try
            {
                File.Delete(tempFile);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"删除临时文件失败 {tempFile}: {ex.Message}");
            }
        }
    }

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

    private sealed class PartDownloadInfo
    {
        public int PartIndex { get; set; }
        public long Start { get; set; }
        public long End { get; set; }
        public long Downloaded { get; set; }
        public DateTime LastActivity { get; set; }
    }
}
