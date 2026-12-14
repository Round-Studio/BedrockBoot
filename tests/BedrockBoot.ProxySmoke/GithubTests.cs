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
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Download.Github;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Enum.Config;

internal static class GithubTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void CheckAddresses()
    {
        const string file = "https://github.com/owner/repo/releases/latest/download/test.zip";
        var auto = GithubSourceResolver.Resolve(file, GithubDownloadMode.Auto);
        Check(auto.Count == 3 && auto[0].IsOfficial &&
              auto[1].Url.AbsoluteUri == "https://mirror.invalid/" + file &&
              auto[2].Url.AbsoluteUri == "https://route.invalid/owner/repo/releases/latest/download/test.zip",
            "Incorrect GitHub template expansion");
        Check(GithubSourceResolver.Classify(new Uri("https://github.com/a/b/archive/refs/heads/main.zip")) ==
              GithubResourceKind.Archive, "Archive classification failed");
        Check(GithubSourceResolver.Classify(new Uri("https://github.com/a/b/raw/main/lip.toml")) ==
              GithubResourceKind.Raw, "Repository raw classification failed");
        Check(GithubSourceResolver.Resolve(file, GithubDownloadMode.OfficialOnly).Single().IsOfficial,
            "Official-only exposes mirrors");
        Check(GithubSourceResolver.Resolve(file, GithubDownloadMode.MirrorFirst)[^1].IsOfficial,
            "Mirror-first missing official fallback");
        Check(GithubSourceResolver.Resolve("https://raw.githubusercontent.com/x/y/main/readme",
            GithubDownloadMode.Auto).Count == 2, "Route template applied to raw host");
        foreach (var url in new[]
                 {
                     "https://api.github.com/repos/x/y/releases/assets/12",
                     "https://github.com/login/oauth/access_token", file + "?token=private",
                     "https://release-assets.githubusercontent.com/file?sig=private",
                     "https://cnb.cool/x/y", "https://mirror.invalid/" + file
                 })
            Check(GithubSourceResolver.Resolve(url, GithubDownloadMode.MirrorFirst).Single().Url.AbsoluteUri == url,
                "Rewrote an opaque address");
    }

    internal static async Task RunAsync(LocalEndpoint proxy)
    {
        CheckAddresses();
        var scratch = Directory.CreateTempSubdirectory("bb-gh-smoke-");
        var target = Path.Combine(scratch.FullName, "asset");
        var downloader = new GithubFilesDownloader(2)
        {
            ExpectedFileSize = LocalEndpoint.Payload.Length,
            ExpectedSha256 = Convert.ToHexString(SHA256.HashData(LocalEndpoint.Payload))
        };

        async Task Run(string first, string second, GithubDownloadMode mode = GithubDownloadMode.Auto,
            bool cancel = false, bool bothFail = false, bool localFailure = false)
        {
            await using var a = new LocalEndpoint();
            await using var b = new LocalEndpoint();
            var sources = new GithubCandidate[]
            {
                new("Github", new Uri(a.Address + first), GithubResourceKind.Release, true),
                new("Mirror", new Uri(b.Address + second), GithubResourceKind.Release, false)
            };
            File.WriteAllText(target, "previous");
            proxy.Requests.Clear();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var progress = new Recorder();
            try
            {
                var output = localFailure ? Path.Combine(target, "child") : target;
                var task = downloader.DownloadFromSourcesAsync(sources, mode, output, progress, cts.Token);
                if (cancel)
                {
                    while (!proxy.Requests.Any(r => first == "/hang" || r.Method == "GET" && r.Range == null))
                        await Task.Delay(10, cts.Token);
                    cts.Cancel();
                    Check(!await task.WaitAsync(TimeSpan.FromSeconds(1)), "Cancellation was not propagated");
                }
                else
                {
                    Check(await task && !bothFail && !localFailure && first != "/auth", "Unexpected completion");
                    Check(File.ReadAllBytes(target).AsSpan().SequenceEqual(LocalEndpoint.Payload), "Corrupt asset");
                }
            }
            catch (AggregateException ex) when (bothFail)
            {
                Check(ex.InnerExceptions.Count == 2, "Missing individual source errors");
            }
            catch (HttpRequestException ex) when (first == "/auth" && ex.StatusCode == HttpStatusCode.ProxyAuthenticationRequired) { }
            catch (IOException) when (localFailure) { }

            var events = proxy.Requests.ToArray();
            Check(a.Requests.IsEmpty && b.Requests.IsEmpty, "GitHub request bypassed system proxy");
            Check(events.Length > 0, "No proxy requests");
            var contactedMirror = events.Any(r => r.Target.StartsWith(b.Address + "/"));
            if (cancel || localFailure || first is "/auth" or "/plain")
                Check(!contactedMirror, "Unexpected mirror request");
            if (cancel || localFailure || bothFail || first == "/auth")
                Check(File.ReadAllText(target) == "previous", "Original file was replaced on failure");
            if (first.StartsWith("/cut/") || first is "/html/plain" or "/corrupt/plain")
            {
                Check(events.Any(r => r.Method == "HEAD" && r.Target == b.Address + second),
                    "Mirror was only probed, never downloaded");
                Check(progress.Messages.Any(m => m.Contains("Switching")), "No switch notification");
            }
            if (first == "/hang" && !cancel)
                Check(contactedMirror, "Slow official source blocked mirror probing");
            if (first == "/plain")
            {
                proxy.Requests.Clear();
                Check(await downloader.DownloadFromSourcesAsync(sources, mode, target, progress, cts.Token),
                    "Warm-cache download failed");
                Check(proxy.Requests.First().Method == "HEAD" && proxy.Requests.All(r => r.Target.StartsWith(a.Address + "/")),
                    "Successful source was probed again");
            }
            if (mode == GithubDownloadMode.MirrorFirst)
                Check(events[0].Target == b.Address + second, "Mirror-first used GitHub first");
            Check(scratch.GetFiles().Length == 1, "Leaked staging file");
        }

        try
        {
            await Run("/plain", "/missing");
            await Run("/cut/plain", "/plain");
            await Run("/cut/range", "/range");
            await Run("/html/plain", "/plain");
            await Run("/corrupt/plain", "/plain");
            await Run("/hang", "/plain");
            await Run("/stall/plain", "/plain", cancel: true);
            await Run("/range", "/missing", GithubDownloadMode.MirrorFirst);
            await Run("/missing", "/missing", bothFail: true);
            await Run("/cut/plain", "/cut/plain", bothFail: true);
            await Run("/hang", "/plain", cancel: true);
            await Run("/auth", "/plain");
            await Run("/range", "/plain", localFailure: true);
            // Public API, single opaque (non-GitHub) URL, no third-party mirrors or secondary probes.
            await using var local = new LocalEndpoint();
            proxy.Requests.Clear();
            Check(await downloader.DownloadAsync(local.Address + "/plain", target), "Opaque URL failed");
            Check(local.Requests.IsEmpty && proxy.Requests.All(r => r.Target == local.Address + "/plain") &&
                  proxy.Requests.First().Method == "HEAD", "Opaque address sent to a mirror");
            Console.WriteLine("PASS github: routing, cold/warm cache, slow origin, single/Range failover, HTML, SHA-256, cancellation, errors");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private sealed class Recorder : IProgress<DownloadProgress>
    {
        public List<string> Messages { get; } = new();
        public void Report(DownloadProgress value)
        {
            if (value.Message.Length > 0) Messages.Add(value.Message);
        }
    }
}
