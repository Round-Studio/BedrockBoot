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

using System.Net;

namespace BedrockBoot.Core.Models.Download;

/// <summary>将响应头超时、网络流读取失败与用户取消、本地文件写入失败分开处理。</summary>
internal static class DownloadHttp
{
    public static bool IsTransient(Exception error) => error is TimeoutException ||
        error is HttpRequestException http && (http.StatusCode is null or HttpStatusCode.RequestTimeout ||
                                               (int)http.StatusCode >= 500);

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request,
        CancellationToken token)
    {
        try
        {
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("等待下载响应超时", ex);
        }
    }

    public static void EnsureRangeResponse(HttpResponseMessage response)
    {
        // 200/416 仍交给原有的单线程回退逻辑。不要把 407、429、5xx 也当作不支持 Range。
        if (response.StatusCode != HttpStatusCode.RequestedRangeNotSatisfiable)
            response.EnsureSuccessStatusCode();
    }
}

/// <summary>每个响应复用一个计时器，只有等待网络数据时计时，写盘和连接间的调度不计时。</summary>
internal sealed class DownloadReader(Stream stream, CancellationToken token) : IDisposable
{
    private readonly CancellationTokenSource _idle = CancellationTokenSource.CreateLinkedTokenSource(token);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);

    public async ValueTask<int> ReadAsync(Memory<byte> buffer)
    {
        _idle.CancelAfter(IdleTimeout);
        try
        {
            return await stream.ReadAsync(buffer, _idle.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("读取下载数据超时", ex);
        }
        catch (IOException ex)
        {
            token.ThrowIfCancellationRequested();
            throw new HttpRequestException("下载连接中断", ex);
        }
        finally
        {
            _idle.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose() => _idle.Dispose();
}
