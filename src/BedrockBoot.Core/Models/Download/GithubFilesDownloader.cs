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
using System.Security.Cryptography;
using BedrockBoot.Core.Models.Download.Github;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Core.Models.Download;

public class GithubFilesDownloader
{
    private readonly int _maxConcurrency;
    private readonly int _bufferSize;
    private readonly int _defaultTimeoutSeconds;

    public GithubFilesDownloader(int maxConcurrency = 4, int bufferSize = 81920, int defaultTimeoutSeconds = 20)
    {
        _maxConcurrency = maxConcurrency;
        _bufferSize = bufferSize;
        _defaultTimeoutSeconds = defaultTimeoutSeconds;
    }

    public long MinimumFileSize { get; init; } = 1;
    public long? ExpectedFileSize { get; init; }
    public string? ExpectedSha256 { get; init; }

    public Task<bool> DownloadAsync(string fileUrl, string savePath,
        IProgress<DownloadProgress>? progressCallback = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(savePath);
        var mode = GithubSourceResolver.Mode;
        return DownloadFromSourcesAsync(GithubSourceResolver.Resolve(fileUrl, mode), mode, savePath,
            progressCallback, cancellationToken);
    }

    internal async Task<bool> DownloadFromSourcesAsync(IReadOnlyList<GithubCandidate> sources,
        GithubDownloadMode mode, string savePath, IProgress<DownloadProgress>? progress, CancellationToken token)
    {
        if (token.IsCancellationRequested) return false;
        if (LauncherHttp.HasInvalidConfiguration)
            throw new InvalidOperationException(Localizer.Get("Settings.Download.Proxy.InvalidActive"));

        var selector = new GithubSourceSelector();
        using var downloader = new MultiThreadDownloader(_maxConcurrency, _bufferSize, _defaultTimeoutSeconds);
        // 每次尝试都写入同目录临时文件。通过校验后才替换目标，绝不拼接不同镜像的内容。
        var staging = Path.Combine(Path.GetDirectoryName(savePath) ?? "", $".github-{Guid.NewGuid():N}.download");
        var switching = false;
        try
        {
            if (sources.Count > 1)
                progress?.Report(new DownloadProgress { Message = Localizer.Get("Core.Github.Selecting") });

            await foreach (var source in selector.SelectAsync(sources, mode, token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var key = switching ? "Core.Github.Switching" : "Core.Github.Downloading";
                var message = Localizer.Get(key, SourceList.GetSourceDisplayName(source.Id));
                Console.WriteLine(message);
                progress?.Report(new DownloadProgress { Message = message });

                try
                {
                    if (!await downloader.DownloadAsync(source.Url.AbsoluteUri, staging, progress, token)
                            .ConfigureAwait(false))
                        return false;

                    await ValidateAsync(source, staging, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested && CanSwitch(ex))
                {
                    // 校验失败的整包不应在下一次传输期间继续占用磁盘。
                    if (File.Exists(staging)) File.Delete(staging);
                    selector.Failed(source, ex);
                    switching = true;
                    continue;
                }

                token.ThrowIfCancellationRequested();
                File.Move(staging, savePath, true);
                GithubSourceSelector.Succeeded(source);
                return true;
            }

            token.ThrowIfCancellationRequested();
            throw selector.AllFailed(Localizer.Get("Core.Github.AllFailed"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(staging)) File.Delete(staging);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"GitHub 临时文件清理失败: {ex.Message}");
            }
        }
    }

    private static bool CanSwitch(Exception error) => error is TimeoutException or RangeNotHonoredException
        or InvalidDataException or HttpRequestException { StatusCode: not HttpStatusCode.ProxyAuthenticationRequired };

    private async Task ValidateAsync(GithubCandidate source, string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        if (file.Length < MinimumFileSize || ExpectedFileSize is { } size && size != file.Length)
            throw new InvalidDataException($"下载长度异常 ({file.Length} bytes)");

        var prefix = new byte[512];
        var read = await file.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false,
            cancellationToken: token).ConfigureAwait(false);
        if (GithubSourceSelector.LooksLikeErrorPage(source, prefix.AsSpan(0, read)))
            throw new InvalidDataException("下载源返回 HTML 错误页");

        if (ExpectedSha256 is null) return;
        file.Position = 0;
        var digest = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        if (!Convert.ToHexString(digest).Equals(ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 校验失败");
    }
}
