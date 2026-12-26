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
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Info;
using BedrockLauncher.Core;

namespace BedrockBoot.Service.Download;

internal static class QuickGameInstall
{
    internal static BuildInfo LatestRelease(IEnumerable<BuildInfo> builds) => builds
        .Where(b => b.Type == MinecraftGameTypeVersion.Release &&
                    (b.BuildType == MinecraftBuildTypeVersion.GDK ||
                     OperatingSystem.IsWindows() && b.BuildType == MinecraftBuildTypeVersion.UWP) &&
                    b.Variations?.Any(v => v.Arch == Architecture.X64 && v.MetaData is { Count: > 0 }) == true &&
                    Version.TryParse(b.ID, out _))
        .OrderByDescending(b => Version.Parse(b.ID))
        .ThenByDescending(b => b.BuildType == MinecraftBuildTypeVersion.GDK)
        .FirstOrDefault() ?? throw new InvalidDataException(I18nManager.Instance["QuickInstall.NoRelease"]);

    internal static async Task<BuildInfo> FetchReleaseAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            return await Task.Run(() => LatestRelease(VersionHelper.GetVersions(true, timeout.Token)), timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException(I18nManager.Instance["QuickInstall.NoRelease"]);
        }
    }

    internal static async Task<string> SelectSourceAsync(BuildInfo build, CancellationToken token)
    {
        var sources = await PlatformCore.GetPackageUrls(build).WaitAsync(TimeSpan.FromSeconds(20), token);
        return await FastestAsync(sources ?? [], async (url, ct) =>
        {
            using var downloader = new MultiThreadDownloader();
            return await downloader.ProbeGameSourceAsync(url, ct);
        }, token);
    }

    // Compare equal-size payloads, not the time to answer HEAD. Keep slow mirrors from
    // blocking the whole round, and give every candidate a chance to run.
    internal static async Task<string> FastestAsync(IEnumerable<GameDownloadUrlInfo> sources,
        Func<string, CancellationToken, Task<(int BytesRead, TimeSpan ReadTime, TimeSpan Latency)>> probe,
        CancellationToken token, TimeSpan? timeout = null)
    {
        var urls = sources.Select(s => s.Url).Where(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https").Distinct(StringComparer.Ordinal).ToArray();
        using var slots = new SemaphoreSlim(4);
        var samples = await Task.WhenAll(urls.Select(async url =>
        {
            await slots.WaitAsync(token);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(5));
                var sample = await probe(url, limit.Token);
                limit.Token.ThrowIfCancellationRequested();
                var speed = sample.BytesRead / Math.Max(sample.ReadTime.TotalSeconds, .001);
                return (Url: url, Speed: speed, Latency: sample.Latency);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                return (Url: url, Speed: 0d, Latency: TimeSpan.MaxValue);
            }
            finally { slots.Release(); }
        }));
        token.ThrowIfCancellationRequested();
        return samples.Where(s => s.Speed > 0).OrderByDescending(s => s.Speed).ThenBy(s => s.Latency)
            .Select(s => s.Url).FirstOrDefault() ?? throw new IOException(I18nManager.Instance["QuickInstall.NoSource"]);
    }

    internal static string PrepareTarget(string folder, BuildInfo build)
    {
        var versions = GameInfoHelper.GetVersionsPath(folder);
        if (GameInfoHelper.GetExistingGameDirectory(folder) == null || !GameInfoHelper.IsGameFolderRegistered(folder))
            throw new IOException(I18nManager.Instance["MainPage.Status.LoadFailed"]);
        CacheFiles.EnsurePlainDirectory(versions);
        if (GameInfoHelper.GetVersionConfigs(folder, verifyEmpty: true).Count != 0)
            throw new IOException(I18nManager.Instance["Integration.Conflict"]);
        var name = GamePackageInstaller.IsValidInstanceName(build.Key) ? build.Key : build.ID;
        if (!GamePackageInstaller.IsValidInstanceName(name) || !CacheFiles.IsKnownMissing(Path.Combine(versions, name)))
            throw new IOException(I18nManager.Instance["Integration.Conflict"]);
        return name;
    }
}
