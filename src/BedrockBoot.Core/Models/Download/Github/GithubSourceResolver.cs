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

using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Core.Models.Download.Github;

public enum GithubResourceKind { Original, Release, Raw, Archive }

public sealed record GithubCandidate(string Id, Uri Url, GithubResourceKind Kind, bool IsOfficial)
{
    // 优先选择不同提供商，避免同一服务的几个入口同时失效。
    internal string Provider => Url.Host is "gh-proxy.com" or "gh-proxy.org" ? "gh-proxy" : Url.Host;
}

/// <summary>文件下载、版本信息、图片及网络测试共用的地址展开规则。不会改变 HTTP 代理策略。</summary>
public static class GithubSourceResolver
{
    public static GithubDownloadMode Mode =>
        BedrockBoot.Core.Global.GlobalModel.Config?.Data?.GithubDownloadMode ?? GithubDownloadMode.Auto;

    // 只展开明确公开的文件地址。API、带参数的签名链接、非标准端口和已套镜像的地址保持原样。
    public static GithubResourceKind Classify(Uri url)
    {
        if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
            url.Query.Length != 0 || url.Fragment.Length != 0)
            return GithubResourceKind.Original;

        var path = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (url.Host == "raw.githubusercontent.com" && path.Length >= 4)
            return GithubResourceKind.Raw;
        if (url.Host != "github.com") return GithubResourceKind.Original;

        return path switch
        {
            [_, _, "releases", "download", _, _, ..] or
            [_, _, "releases", "latest", "download", _, ..] => GithubResourceKind.Release,
            [_, _, "raw", _, _, ..] => GithubResourceKind.Raw,
            [_, _, "archive", _, ..] => GithubResourceKind.Archive,
            _ => GithubResourceKind.Original
        };
    }

    public static IReadOnlyList<GithubCandidate> Resolve(string url, GithubDownloadMode mode,
        IReadOnlyList<string>? extraPrefixes = null)
    {
        var original = new Uri(url, UriKind.Absolute);
        var kind = Classify(original);
        var official = new GithubCandidate("Github", original, kind, true);
        if (kind == GithubResourceKind.Original ||
            mode is not (GithubDownloadMode.Auto or GithubDownloadMode.MirrorFirst))
            return [official];

        var seen = new HashSet<string>(StringComparer.Ordinal) { original.AbsoluteUri };
        var mirrors = new List<GithubCandidate>();
        void Add(string? id, string pattern)
        {
            if (!pattern.Contains("{url}") && !pattern.Contains("{route}")) return;
            if (pattern.Contains("{route}") && original.Host != "github.com") return;

            var address = pattern.Replace("{url}", original.AbsoluteUri)
                .Replace("{route}", original.AbsolutePath.TrimStart('/'));
            if (!Uri.TryCreate(address, UriKind.Absolute, out var mirror) ||
                mirror.Scheme != Uri.UriSchemeHttps || mirror.UserInfo.Length != 0 ||
                !seen.Add(mirror.AbsoluteUri)) return;

            mirrors.Add(new GithubCandidate(id ?? mirror.Host, mirror, kind, false));
        }

        if (extraPrefixes != null)
            foreach (var prefix in extraPrefixes) Add(null, prefix);
        foreach (var (id, pattern) in SourceList.UpdateDownloadSources)
            Add(id, pattern);

        return mode == GithubDownloadMode.MirrorFirst ? [.. mirrors, official] : [official, .. mirrors];
    }
}
