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

/// <summary>在发送请求前校验每一跳地址，而不是在自动重定向后才检查响应。</summary>
internal sealed class ValidatedDownloadHandler(HttpMessageHandler inner, Func<Uri, bool> validate)
    : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var current = request;
        try
        {
            for (var hop = 0; ; hop++)
            {
                if (current.RequestUri is not { IsAbsoluteUri: true } uri || !validate(uri))
                    throw new InvalidDataException("下载地址不在允许的文件来源中");

                var response = await base.SendAsync(current, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or
                    HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                    return response;

                var location = response.Headers.Location;
                response.Dispose();
                if (hop >= 5 || location == null || current.Method != HttpMethod.Get && current.Method != HttpMethod.Head)
                    throw new InvalidDataException("下载地址重定向无效");

                var target = location.IsAbsoluteUri ? location : new Uri(uri, location);
                if (!validate(target)) throw new InvalidDataException("下载重定向目标不在允许的文件来源中");
                var next = new HttpRequestMessage(current.Method, target)
                {
                    Version = current.Version,
                    VersionPolicy = current.VersionPolicy
                };
                foreach (var header in current.Headers)
                {
                    if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!uri.Authority.Equals(target.Authority, StringComparison.OrdinalIgnoreCase) &&
                        (header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
                         header.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ||
                         header.Key.Equals("x-api-key", StringComparison.OrdinalIgnoreCase))) continue;
                    next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
                if (!ReferenceEquals(current, request)) current.Dispose();
                current = next;
            }
        }
        finally
        {
            if (!ReferenceEquals(current, request)) current.Dispose();
        }
    }
}
