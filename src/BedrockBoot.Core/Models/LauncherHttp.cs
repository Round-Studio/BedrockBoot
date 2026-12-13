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
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Core.Models;

/// <summary>Transport policy for HTTP(S) clients owned by the launcher.</summary>
public static class LauncherHttp
{
    private sealed record Policy(HttpProxyMode Mode, Uri? Proxy, bool IsValid);

    private static readonly Policy Default = new(HttpProxyMode.System, null, true);
    private static Policy? _configured;
    private static Policy Current => Volatile.Read(ref _configured) ?? Default;

    public static HttpProxyMode ActiveMode => Current.Mode;
    public static bool HasInvalidConfiguration => !Current.IsValid;
    public static bool AllowsDirectIpProbe => Current is { Mode: HttpProxyMode.Direct, IsValid: true };

    /// <summary>Set once at startup, before constructing clients. UI edits take effect after restart.</summary>
    public static void Configure(HttpProxyMode mode, string? address)
    {
        Uri? proxy = null;
        var valid = mode switch
        {
            HttpProxyMode.System or HttpProxyMode.Direct => true,
            HttpProxyMode.Custom => TryParseProxyAddress(address, out proxy),
            _ => false
        };
        Interlocked.CompareExchange(ref _configured, new Policy(mode, proxy, valid), null);
    }

    public static bool TryParseProxyAddress(string? address, out Uri? proxy)
    {
        proxy = null;
        var input = address?.Trim();
        if (string.IsNullOrEmpty(input) ||
            !input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            input.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) ||
            input.IndexOfAny(['@', '?', '#', '\\']) >= 0 ||
            !Uri.TryCreate(input, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttp ||
            endpoint.HostNameType is UriHostNameType.Unknown or UriHostNameType.Basic ||
            endpoint.Port <= 0 ||
            !string.IsNullOrEmpty(endpoint.UserInfo) ||
            // Reject paths even if URI canonicalization would normalize them to "/".
            (input.AsSpan(7).IndexOf('/') is var slash && slash >= 0 && slash != input.Length - 8) ||
            endpoint.AbsolutePath != "/")
            return false;

        proxy = endpoint;
        return true;
    }

    public static HttpMessageHandler CreateHandler() => Apply(new HttpClientHandler());

    public static HttpMessageHandler Apply(HttpClientHandler handler)
    {
        var policy = Current;
        if (!policy.IsValid) return Reject(handler);
        handler.UseProxy = policy.Mode != HttpProxyMode.Direct;
        handler.Proxy = GetCustomProxy(policy);
        return handler;
    }

    public static HttpMessageHandler Apply(SocketsHttpHandler handler)
    {
        var policy = Current;
        if (!policy.IsValid) return Reject(handler);
        handler.UseProxy = policy.Mode != HttpProxyMode.Direct;
        handler.Proxy = GetCustomProxy(policy);
        return handler;
    }

    private static IWebProxy? GetCustomProxy(Policy policy) =>
        policy.Proxy is { } address ? new WebProxy(address, BypassOnLocal: false) : null;

    private static HttpMessageHandler Reject(HttpMessageHandler handler)
    {
        handler.Dispose();
        return new InvalidProxyHandler();
    }

    private sealed class InvalidProxyHandler : HttpMessageHandler
    {
        private static HttpRequestException Error() =>
            new("Invalid BedrockBoot proxy configuration. Check Download settings and restart the launcher.");

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw Error();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(Error());
    }
}
