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
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Download.Scheduling;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Enum.Config;

if (args.Length != 0)
{
    await RunAsync(args[0]);
    return;
}

// Fresh processes are necessary: both .NET's default proxy and the launcher policy
// capture their settings during initialization.
foreach (var scenario in new[] { "direct", "legacy-default", "system", "custom", "bypass", "invalid", "unavailable", "https", "https-system", "downloads", "github" })
{
    var process = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(process.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        process.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    process.ArgumentList.Add(scenario);
    using var child = Process.Start(process)!;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    try { await child.WaitForExitAsync(timeout.Token); }
    catch (OperationCanceledException)
    {
        child.Kill(entireProcessTree: true);
        throw new Exception($"Timed out: {scenario}");
    }
    Check(child.ExitCode == 0, $"Scenario failed: {scenario}");
}

static async Task RunAsync(string scenario)
{
    foreach (var valid in new[] { "http://127.0.0.1:7890", " http://proxy.local/ ", "http://[::1]:8080" })
        Check(LauncherHttp.TryParseProxyAddress(valid, out _), $"Expected valid address: {valid}");
    foreach (var invalid in new[] { "", "proxy:8080", "https://proxy:443", "socks5://localhost:1080", "http://u:p@proxy",
                 "http://@proxy", "http://proxy:0", "http://proxy:65536", "http://proxy/path/..", "http://proxy?#" })
        Check(!LauncherHttp.TryParseProxyAddress(invalid, out _), $"Expected invalid address: {invalid}");

    await using var origin = new LocalEndpoint();
    await using var proxy = new LocalEndpoint();
    // Never inherit the developer/CI host proxy. Test only two loopback listeners.
    foreach (var key in new[] { "http_proxy", "https_proxy", "all_proxy", "no_proxy" })
    {
        Environment.SetEnvironmentVariable(key, null);
        Environment.SetEnvironmentVariable(key.ToUpperInvariant(), null);
    }
    // Direct and custom must ignore an environment proxy that cannot connect.
    var envAddress = scenario is "direct" or "custom" ? "http://127.0.0.1:1" : proxy.Address;
    Environment.SetEnvironmentVariable("http_proxy", envAddress);
    Environment.SetEnvironmentVariable("HTTP_PROXY", envAddress);
    Environment.SetEnvironmentVariable("https_proxy", envAddress);
    Environment.SetEnvironmentVariable("HTTPS_PROXY", envAddress);
    if (scenario is "bypass" or "custom")
    {
        Environment.SetEnvironmentVariable("no_proxy", "127.0.0.1");
        Environment.SetEnvironmentVariable("NO_PROXY", "127.0.0.1");
    }

    switch (scenario)
    {
        case "legacy-default":
            Check(LauncherHttp.ActiveMode == HttpProxyMode.System, "Default policy is not System");
            break;
        case "direct":
            LauncherHttp.Configure(HttpProxyMode.Direct, null);
            LauncherHttp.Configure(HttpProxyMode.Custom, proxy.Address);
            Check(LauncherHttp.AllowsDirectIpProbe, "The running policy changed without restart");
            break;
        case "https-system":
        case "github":
        case "system":
        case "bypass":
            LauncherHttp.Configure(HttpProxyMode.System, null);
            break;
        case "invalid":
            LauncherHttp.Configure(HttpProxyMode.Custom, "http://u:p@127.0.0.1");
            Check(LauncherHttp.HasInvalidConfiguration, "Invalid mode did not fail closed");
            break;
        case "unavailable":
            LauncherHttp.Configure(HttpProxyMode.Custom, "http://127.0.0.1:1");
            break;
        default:
            LauncherHttp.Configure(HttpProxyMode.Custom, proxy.Address);
            break;
    }

    if (scenario != "direct")
        Check(!LauncherHttp.AllowsDirectIpProbe, "The active policy permits a raw IP probe");

    using var client = new HttpClient(LauncherHttp.CreateHandler()) { Timeout = TimeSpan.FromSeconds(5) };
    if (scenario is "invalid" or "unavailable")
    {
        try
        {
            await client.GetAsync(origin.Address + "/status");
            throw new Exception("Unexpected success");
        }
        catch (HttpRequestException)
        {
            Check(origin.Requests.IsEmpty && proxy.Requests.IsEmpty, "Request fell back to another network route");
        }
        Console.WriteLine($"PASS {scenario}");
        return;
    }

    if (scenario == "github")
    {
        await GithubTests.RunAsync(proxy);
        return;
    }

    if (scenario is "https" or "https-system")
    {
        var target = new UriBuilder(origin.Address) { Scheme = "https", Path = "tls" }.Uri;
        // The proxy accepts CONNECT and becomes the fixture origin after the
        // tunnel is established. Default validation must still reject its cert.
        try
        {
            await client.GetAsync(target);
            throw new Exception("An untrusted certificate was unexpectedly accepted");
        }
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException) { }

        using var trusted = new HttpClient(LauncherHttp.Apply(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (request, certificate, _, _) =>
                request.RequestUri == target && certificate?.Thumbprint == proxy.TlsCertificate.Thumbprint
        })) { Timeout = TimeSpan.FromSeconds(5) };
        Check((await trusted.GetByteArrayAsync(target)).AsSpan().SequenceEqual(LocalEndpoint.Payload),
            "HTTPS body incorrect after CONNECT");
        Check(origin.Requests.IsEmpty &&
              proxy.Requests.Count(r => r.Method == "CONNECT" && r.Target == target.Authority) == 2 &&
              proxy.Requests.Count(r => r.Method == "GET" && r.Target == "/tls") == 1,
            "HTTPS connection did not use the selected proxy");
        Console.WriteLine($"PASS {scenario}: CONNECT and TLS certificate validation");
        return;
    }

    if (scenario != "downloads")
    {
        Check((await client.GetByteArrayAsync(origin.Address + "/status")).AsSpan().SequenceEqual(LocalEndpoint.Payload),
            "HTTP response did not arrive intact");
        var routed = scenario is "custom" or "system" or "legacy-default";
        Check(origin.Requests.Count == (routed ? 0 : 1) && proxy.Requests.Count == (routed ? 1 : 0),
            "Wrong route for mode");
        if (routed)
            Check(proxy.Requests.Single().Target == origin.Address + "/status", "Proxy did not receive the absolute target");
        Console.WriteLine($"PASS {scenario}");
        return;
    }

    var scratch = Directory.CreateTempSubdirectory("bb-proxy-smoke-").FullName;
    PathsList.TempPath = Path.Combine(scratch, "parts");
    try
    {
        using var downloader = new MultiThreadDownloader(defaultTimeoutSeconds: 6);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));

        foreach (var path in new[] { "probe", "probe/plain", "probe/range-ignored" })
            Check((await downloader.ProbeGameSourceAsync(origin.Address + "/" + path, timeout.Token)).BytesRead == 1024 * 1024,
                $"{path} did not read a bounded sample");
        var clock = Stopwatch.StartNew();
        var sample = await downloader.ProbeGameSourceAsync(origin.Address + "/timed-probe", timeout.Token);
        Check(sample.Latency.TotalMilliseconds >= 120 && sample.ReadTime.TotalMilliseconds >= 80 &&
              (clock.Elapsed - sample.Latency - sample.ReadTime).TotalMilliseconds >= 180,
            $"Overlapping probe timers: total={clock.Elapsed}, headers={sample.Latency}, read={sample.ReadTime}");
        Check(proxy.Requests.Any(r => r.Target.EndsWith("/probe") && r.Range == "bytes=0-1048575"),
            "Game probe skipped the real Range request");
        foreach (var path in new[] { "agent-blocked", "range-blocked", "bad-range", "error-page" })
        {
            try
            {
                await downloader.ProbeGameSourceAsync(origin.Address + "/" + path, timeout.Token);
                throw new Exception($"Game probe accepted {path}");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden &&
                                                  path is "agent-blocked" or "range-blocked") { }
            catch (InvalidDataException) when (path is "bad-range" or "error-page") { }
        }
        Console.WriteLine("PASS game probes: sample, plain, ignored Range, UA/Range 403, invalid range, HTML");

        var queue = new BlockAllocator(101, 2);
        Check(queue.TryTake(out var left) && left == new BlockRange(0, 50), "Initial left half");
        Check(queue.TryTake(out var right) && right == new BlockRange(51, 100) && queue.IsEmpty, "Initial right half");
        using var a = new InflightBlock(0, left, timeout.Token);
        using var b = new InflightBlock(1, right, timeout.Token);
        var registry = new InflightRegistry();
        registry.Add(a);
        registry.Add(b);
        a.Advance(11);
        b.Advance(2);
        Check(registry.CanSplit(20) && registry.TrySteal(2, 20) == new BlockRange(77, 100) && b.End == 76,
            "New worker must split the largest remaining range");
        Check(registry.TrySteal(3, 20) == new BlockRange(31, 50) && a.End == 30 && !registry.CanSplit(20),
            "Split must use the write cursor and respect minimum size");
        var recorder = new DownloadRecorder();
        var manager = new ProgressManager(100, recorder);
        manager.RecordWrite(1, 50, 10, 50, 10);
        manager.RecordWrite(2, 0, 20, 20, 20);
        manager.ReportProgress();
        var first = recorder.Last!;
        manager.RecordWrite(2, 60, 15, 40, 15);
        manager.ReportProgress();
        Check(first.DownloadedBytes == 30 && first.Segments!.Select(s => s.Start).SequenceEqual(new long[] { 0, 50 }),
            "Reassigning a worker changed an earlier snapshot");
        Check(recorder.Last!.Segments!.Sum(s => s.Length) == 45, "Lost a range after handoff");
        manager.ResetPart(2, 60, 15);
        manager.ReportProgress();
        Check(recorder.Last.DownloadedBytes == 30 && recorder.Last.Segments!.Length == 2,
            "Incorrect fixed chunk rollback");

        GlobalModel.Config.Data.IsUseStaticChunkDownload = false;
        var rampUrl = origin.Address + "/ramp";
        var rampFile = Path.Combine(scratch, "ramp");
        var rampRecorder = new DownloadRecorder();
        Check(await downloader.DownloadAsync(rampUrl, rampFile, rampRecorder, timeout.Token), "Ramp canceled");
        var half = LocalEndpoint.Payload.Length / 2;
        var split = (half + 65536) / 2;
        var ranges = proxy.Requests.Where(r => r.Target == rampUrl).Select(r => r.Range).ToArray();
        Check(ranges.Contains($"bytes={split}-{half - 1}") &&
              ranges.Contains($"bytes={half + split}-{2 * half - 1}"), "New connections were not distributed");
        Check(rampRecorder.SawSeparatedRanges, "No intermediate segment snapshot");
        Check(File.ReadAllBytes(rampFile).AsSpan().SequenceEqual(LocalEndpoint.Payload), "Split payload mismatch");
        Console.WriteLine("PASS adaptive ramp: 2 to 4 connections, disjoint writes, full payload");

        foreach (var (path, legacy, isRange, isFallback) in new[]
                 {
                     ("adaptive", false, true, false), ("legacy", true, true, false),
                     ("range-ignored", false, true, true), ("plain", false, false, true)
                 })
        {
            GlobalModel.Config.Data.IsUseStaticChunkDownload = legacy;
            var output = Path.Combine(scratch, path);
            var reports = new DownloadRecorder();
            Check(await downloader.DownloadAsync(origin.Address + "/" + path, output, reports, timeout.Token),
                $"{path} canceled");
            Check(reports.Last?.DownloadedBytes == LocalEndpoint.Payload.Length, $"{path} wrong final progress");
            Check(isFallback ? reports.Last!.Segments == null :
                reports.Last!.Segments is [{ Start: 0, IsActive: false } segment] &&
                segment.Length == LocalEndpoint.Payload.Length, $"{path} wrong final segments");
            Check(File.ReadAllBytes(output).AsSpan().SequenceEqual(LocalEndpoint.Payload), $"{path} payload mismatch");
            var requests = proxy.Requests.Where(r => r.Target == origin.Address + "/" + path).ToArray();
            if (path == "adaptive")
                Check(requests.Any(r => r.Range == $"bytes={LocalEndpoint.Payload.Length / 2}-{LocalEndpoint.Payload.Length - 1}"),
                    "Adaptive worker did not request the second half");
            Check(requests.Any(r => r.Method == "HEAD"), $"{path} missing proxied HEAD");
            Check(requests.Any(r => r.Range != null) == isRange, $"{path} incorrect proxied Range traffic");
            Check(requests.Any(r => r.Method == "GET" && r.Range == null) == isFallback,
                $"{path} incorrect proxied single-stream traffic");
        }

        foreach (var path in new[] { "resume", "no-tag", "weak", "ignored", "bad-offset", "changed", "416", "unknown" })
        {
            var url = origin.Address + "/retry/" + path;
            var output = Path.Combine(scratch, path);
            Check(await downloader.DownloadAsync(url, output, cancellationToken: timeout.Token), $"{path} canceled");
            Check(File.ReadAllBytes(output).AsSpan().SequenceEqual(LocalEndpoint.Payload), $"{path} payload mismatch");
            var gets = proxy.Requests.Where(r => r.Target == url && r.Method == "GET").ToArray();
            Check(gets.Length == (path is "bad-offset" or "changed" or "416" ? 3 : 2), $"{path} unexpected attempts");
            var canResume = path is not ("no-tag" or "weak");
            Check(gets[1].Range == (canResume ? "bytes=65536-" : null), $"{path} wrong retry offset");
            if (canResume) Check(gets[1].IfRange == "\"v1\"", $"{path} missing If-Range");
            if (gets.Length == 3) Check(gets[2].Range == null, $"{path} did not restart");
        }

        var original = Path.Combine(scratch, "original");
        File.WriteAllText(original, "keep");
        foreach (var path in new[] { "cut/plain", "retry/forbidden" })
        {
            var url = origin.Address + "/" + path;
            try
            {
                await downloader.DownloadAsync(url, original, cancellationToken: timeout.Token);
                throw new Exception($"{path} unexpectedly succeeded");
            }
            catch (HttpRequestException ex) when (path == "cut/plain" ? ex.StatusCode == null :
                                                 ex.StatusCode == HttpStatusCode.Forbidden) { }
            Check(proxy.Requests.Count(r => r.Target == url && r.Method == "GET") == (path == "cut/plain" ? 4 : 1),
                $"{path} incorrect retry limit");
            Check(File.ReadAllText(original) == "keep" && !File.Exists(original + ".part"), "Failed download leaked");
        }
        using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
        {
            var url = origin.Address + "/retry/cancel";
            var task = downloader.DownloadAsync(url, original, cancellationToken: cancel.Token);
            while (!File.Exists(original + ".part") || new FileInfo(original + ".part").Length < 65536)
                await Task.Delay(10, timeout.Token);
            cancel.Cancel();
            Check(!await task && !File.Exists(original + ".part") && File.ReadAllText(original) == "keep",
                "Cancellation damaged existing file");
            Check(proxy.Requests.Count(r => r.Target == url && r.Method == "GET") == 1, "Retried after cancellation");
        }
        Console.WriteLine("PASS single-stream retries: resume, restart, invalid ranges, unknown size, limits, cancellation");

        using var single = new SingleThreadDownloader();
        var result = Path.Combine(scratch, "single");
        Check(await single.DownloadAsync(origin.Address + "/single", result, cancellationToken: timeout.Token),
            "SingleThreadDownloader failed");
        Check(File.ReadAllBytes(result).AsSpan().SequenceEqual(LocalEndpoint.Payload), "Single-thread payload mismatch");
        Check(proxy.Requests.Any(r => r.Target == origin.Address + "/single"), "SingleThreadDownloader bypassed proxy");
        Check(origin.Requests.IsEmpty, "At least one probe or transfer bypassed the proxy");
    }
    finally
    {
        Directory.Delete(scratch, recursive: true);
    }
    Console.WriteLine("PASS downloads: adaptive, legacy, Range ignored, no Range, single-thread");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class DownloadRecorder : IProgress<DownloadProgress>
{
    public DownloadProgress? Last { get; private set; }
    public bool SawSeparatedRanges { get; private set; }

    public void Report(DownloadProgress value)
    {
        Last = value;
        if (value.Segments is { Length: > 1 } segments)
        {
            SawSeparatedRanges |= segments[0].Start + segments[0].Length < segments[1].Start;
            if (segments.Sum(s => s.Length) != value.DownloadedBytes)
                throw new InvalidDataException("Range lengths differ from total");
        }
    }
}

sealed class LocalEndpoint : IAsyncDisposable
{
    internal static readonly byte[] Payload = Enumerable.Range(0, 5 * 1024 * 1024)
        .Select(i => (byte)((i * 31 + i / 13) % 251)).ToArray();
    internal sealed record Request(string Method, string Target, string? Range, string? IfRange);
    public ConcurrentQueue<Request> Requests { get; } = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listening;
    private readonly Lazy<X509Certificate2> _tlsCertificate = new(CreateTlsCertificate);
    public X509Certificate2 TlsCertificate => _tlsCertificate.Value;
    public string Address => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public LocalEndpoint()
    {
        _listener.Start();
        _listening = ListenAsync();
    }

    private async Task ListenAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = ReplyAsync(connection);
            }
        }
        catch (OperationCanceledException) { }
    }

    private static X509Certificate2 CreateTlsCertificate()
    {
        using var key = RSA.Create(2048);
        var certificate = new CertificateRequest("CN=BedrockBoot loopback test", key, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        certificate.CertificateExtensions.Add(names.Build());
        using var generated = certificate.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // PKCS#12 import gives Windows Schannel a usable server key without installing a trusted certificate.
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), string.Empty);
    }

    private async Task ReplyAsync(TcpClient connection)
    {
        using (connection)
        {
            try { await ReplyAsync(connection.GetStream()); }
            catch (IOException) { } // Client may abort a rejected Range response or TLS connection.
            catch (AuthenticationException) { } // The first certificate validation is expected to fail.
            catch (OperationCanceledException) { }
        }
    }

    private async Task ReplyAsync(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var line = await reader.ReadLineAsync(_stop.Token);
        var parts = line?.Split(' ');
        if (parts is not { Length: 3 }) return;
        var downloaderAgent = false;
        string? ifRange = null;
        string? range = null;
        while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(_stop.Token)))
            if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                range = line[6..].Trim();
            else if (line.StartsWith("If-Range:", StringComparison.OrdinalIgnoreCase))
                ifRange = line[9..].Trim();
            else if (line.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
                downloaderAgent = line.Contains("ImprovedMultiThreadDownloader");

        var (method, target) = (parts[0], parts[1]);
        Requests.Enqueue(new Request(method, target, range, ifRange));
        if (method == "CONNECT")
        {
            await stream.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), _stop.Token);
            using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = TlsCertificate
            }, _stop.Token);
            await ReplyAsync(tls);
            return;
        }
        if (range != null && target.EndsWith("/retry/416"))
        {
            await stream.WriteAsync("HTTP/1.1 416 Range Not Satisfiable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
            return;
        }
        if ((method == "GET" && target.EndsWith("/retry/forbidden")) ||
            (target.EndsWith("/agent-blocked") && downloaderAgent) ||
            (target.EndsWith("/range-blocked") && range != null))
        {
            await stream.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
            return;
        }
        if (target.EndsWith("/hang"))
        {
            await Task.Delay(TimeSpan.FromSeconds(15), _stop.Token);
            return;
        }
        if (target.EndsWith("/missing") || target.EndsWith("/auth"))
        {
            var status = target.EndsWith("/missing") ? "404 Not Found" : "407 Proxy Authentication Required";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), _stop.Token);
            return;
        }
        var end = Payload.Length - 1;
        var start = 0;
        var retry = target.Contains("/retry/");
        var rangeIgnored = target.EndsWith("/retry/ignored") || target.EndsWith("/range-ignored", StringComparison.Ordinal);
        var advertisesRange = !retry && !target.EndsWith("/plain", StringComparison.Ordinal) &&
                              !target.EndsWith("/single", StringComparison.Ordinal);
        var partial = range != null && (advertisesRange || retry) && !rangeIgnored;
        if (partial)
        {
            var values = range![6..].Split('-');
            start = int.Parse(values[0]);
            if (values[1].Length != 0) end = Math.Min(end, int.Parse(values[1]));
        }
        if (partial && (target.EndsWith("/bad-range") || target.EndsWith("/retry/bad-offset"))) start++;
        if (target.EndsWith("/timed-probe"))
            await Task.Delay(method == "HEAD" ? 220 : 150, _stop.Token);
        var header = $"HTTP/1.1 {(partial ? "206 Partial Content" : "200 OK")}\r\n" +
                     (method == "HEAD" && target.EndsWith("/retry/unknown") ? "" :
                         $"Content-Length: {end + 1 - start}\r\n") +
                     (target.EndsWith("/retry/weak") ? "ETag: W/\"v1\"\r\n" :
                      retry && !target.EndsWith("/no-tag") ?
                         (partial && target.EndsWith("/changed") ? "ETag: \"v2\"\r\n" : "ETag: \"v1\"\r\n") : "") +
                     (target.EndsWith("/error-page") ? "Content-Type: text/html\r\n" : "") +
                     (advertisesRange ? "Accept-Ranges: bytes\r\n" : "") +
                     (partial ? $"Content-Range: bytes {start}-{end}/{Payload.Length}\r\n" : "") +
                     "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), _stop.Token);
        if (method == "HEAD") return;
        if (target.EndsWith("/timed-probe")) await Task.Delay(110, _stop.Token);
        var body = Payload.AsMemory(start, end + 1 - start);
        if (target.EndsWith("/ramp") && partial && body.Length == Payload.Length / 2)
        {
            // Keep both initial requests alive through warmup, with known write cursors.
            await stream.WriteAsync(body[..65536], _stop.Token);
            body = body[65536..];
            var wait = Stopwatch.StartNew();
            while (Requests.Count(r => r.Target == target && r.Range != null) < 4 && wait.ElapsedMilliseconds < 4500)
                await Task.Delay(20, _stop.Token);
        }
        if (retry && Requests.Count(r => r.Target == target && r.Method == "GET") == 1)
            body = body[..(target.EndsWith("/retry/cancel") ? 262144 : 65536)];
        if (range != "bytes=0-65535")
        {
            // Probes succeed. Only real requests fail, including retries on the same endpoint.
            if (target.EndsWith("/cut/plain") || target.EndsWith("/cut/range"))
                body = body[..(body.Length / 2)];
            if (target.EndsWith("/stall/plain"))
            {
                await stream.WriteAsync(body[..1024], _stop.Token);
                await Task.Delay(TimeSpan.FromSeconds(15), _stop.Token);
                return;
            }
            if (target.EndsWith("/corrupt/plain"))
            {
                var corrupt = body.ToArray();
                corrupt[^1] ^= 1;
                body = corrupt;
            }
            if (target.EndsWith("/html/plain"))
            {
                var html = body.ToArray();
                "<!doctype html>"u8.CopyTo(html);
                body = html;
            }
        }
        await stream.WriteAsync(body, _stop.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _listening;
        _listener.Stop();
        if (_tlsCertificate.IsValueCreated) _tlsCertificate.Value.Dispose();
        _stop.Dispose();
    }
}
