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
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;

public static class McpedlUrlHelper
{
    private static readonly Regex SlugPattern = new(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,200}\z",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex SizeSuffix = new(@"\s*\(\s*\d+(?:[.,]\d+)?\s*(?:[KMGT]?i?B)\s*\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly string[] PackageExtensions = [".mcpack", ".mcaddon", ".mcworld", ".mctemplate", ".zip"];

    /// <summary>Accept a bare slug or a single MCPEDL project URL; optionally a Bedrock CurseForge project URL.</summary>
    public static bool TryGetSlug(string input, bool allowCurseForge, out string slug)
    {
        slug = string.Empty;
        var value = WebUtility.HtmlDecode(input ?? string.Empty).Trim();
        if (SlugPattern.IsMatch(value))
        {
            slug = value;
            return true;
        }

        if (value.StartsWith("mcpedl.com/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("www.mcpedl.com/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("curseforge.com/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("www.curseforge.com/", StringComparison.OrdinalIgnoreCase))
            value = "https://" + value;

        if (value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || value.Contains('\\') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)
            return false;

        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var isMcpedl = uri.IdnHost.Equals("mcpedl.com", StringComparison.OrdinalIgnoreCase) ||
                       uri.IdnHost.Equals("www.mcpedl.com", StringComparison.OrdinalIgnoreCase);
        var isCurseForge = uri.IdnHost.Equals("curseforge.com", StringComparison.OrdinalIgnoreCase) ||
                           uri.IdnHost.Equals("www.curseforge.com", StringComparison.OrdinalIgnoreCase);
        if (!(isMcpedl && parts.Length == 1) &&
            !(allowCurseForge && isCurseForge && parts.Length == 3 &&
              parts[0].Equals("minecraft-bedrock", StringComparison.OrdinalIgnoreCase) &&
              parts[1] is "addons" or "maps" or "texture-packs" or "skin-packs" or "scripts"))
            return false;

        var candidate = Uri.UnescapeDataString(parts[^1]);
        if (!SlugPattern.IsMatch(candidate)) return false;
        slug = candidate;
        return true;
    }

    /// <summary>Normalize only HTTP(S) links. Relative links use the MCPEDL website; queries stay intact.</summary>
    public static string NormalizeLink(string? input)
    {
        var value = WebUtility.HtmlDecode(input ?? string.Empty).Trim();
        if (value.Length == 0 || value.Any(char.IsControl) || value.Contains('\\')) return string.Empty;
        if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            if (!Uri.TryCreate(new Uri("https://mcpedl.com/"), value, out uri)) return string.Empty;
        }
        if ((uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            !string.IsNullOrEmpty(uri.UserInfo)) return string.Empty;
        return new UriBuilder(uri) { Fragment = string.Empty }.Uri.AbsoluteUri;
    }

    /// <summary>Use this validator for the initial request AND every actual redirect request.</summary>
    public static bool IsDirectDownload(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !(IsHostOrSubdomain(uri.IdnHost, "mcpedl.com") || IsHostOrSubdomain(uri.IdnHost, "forgecdn.net")))
            return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (path.Any(char.IsControl) || path.Contains('\\')) return false;
        // An extension in a query parameter does not turn a landing page into a direct file.
        return PackageExtensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    public static string SafeFileName(string name, string fallback = "download")
    {
        var value = SizeSuffix.Replace(WebUtility.HtmlDecode(name ?? string.Empty), string.Empty).Trim();
        value = new string(value.Select(c => char.IsControl(c) || c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*'
            ? '_' : c).ToArray()).Trim(' ', '.');
        if (string.IsNullOrEmpty(value))
            value = string.IsNullOrWhiteSpace(fallback) || fallback == name ? "download" : SafeFileName(fallback);
        var stem = value.Split('.')[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(stem, @"\A(?:COM|LPT)[1-9]\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1))) value = "_" + value;
        if (value.Length > 180)
        {
            var extension = Path.GetExtension(value);
            if (extension.Length > 20) extension = string.Empty;
            value = value[..(180 - extension.Length)].TrimEnd(' ', '.') + extension;
        }
        return value;
    }

    private static bool IsHostOrSubdomain(string host, string domain) =>
        host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
}
