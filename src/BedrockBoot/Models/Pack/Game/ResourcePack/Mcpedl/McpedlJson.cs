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
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using HtmlAgilityPack;

namespace BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;

internal static class McpedlJson
{
    internal sealed record ApiPage(IReadOnlyList<McpedlProject> Results, int Total, int Page, int PageCount);

    internal static ApiPage Search(JsonElement root, int requestedPage)
    {
        var results = Required(root, "results", JsonValueKind.Array);
        var meta = Required(root, "meta", JsonValueKind.Object);
        var total = RequiredInt(meta, "total", 0);
        var page = RequiredInt(meta, "page", 1);
        var size = RequiredInt(meta, "page_size", 1);
        var count = RequiredInt(meta, "page_count", 0);
        if (page != requestedPage || size != 20 || results.GetArrayLength() > 20 ||
            count != (int)(((long)total + 19) / 20))
            throw Schema("Search pagination does not match the fixed 20-record MCPEDL API contract.");
        var projects = results.EnumerateArray().Select(Project).ToArray();
        if (projects.Length > Math.Max(0L, Math.Min(20L, (long)total - ((long)page - 1) * 20)))
            throw Schema("Search results exceed the reported total.");
        return new ApiPage(Array.AsReadOnly(projects), total, page, count);
    }

    internal static McpedlProject Detail(JsonElement root) => Project(Required(root, "data", JsonValueKind.Object));

    private static McpedlProject Project(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Schema("A project must be an object.");
        var slug = Text(value, "slug");
        if (!McpedlUrlHelper.TryGetSlug(slug, false, out var normalizedSlug) || normalizedSlug != slug)
            throw Schema("A project has no valid slug.");
        var user = Optional(value, "user", JsonValueKind.Object);
        var author = FirstPlain(Text(user, "display_name"), Text(user, "username"),
            Text(value, "display_name"), Text(value, "user_nicename"), Text(value, "username"));
        var images = Values(value, "submission_images", item =>
            item.ValueKind == JsonValueKind.String ? McpedlUrlHelper.NormalizeLink(item.GetString()) :
            throw Schema("submission_images must contain strings."));
        var labels = Values(value, "cf_tags", item => Plain(Text(item, "name")))
            .Concat(Values(value, "tags", item => item.ValueKind == JsonValueKind.String ? Plain(item.GetString()) : Plain(Text(item, "name"))))
            .Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new McpedlProject
        {
            Slug = slug,
            Title = FirstPlain(Text(value, "title"), slug),
            Summary = FirstPlain(Text(value, "summary"), Text(value, "short_description"), Text(value, "introduction")),
            IconUrl = McpedlUrlHelper.NormalizeLink(Text(value, "image")),
            Authors = author.Length == 0 ? Array.Empty<string>() : Array.AsReadOnly(new[] { author }),
            Images = Array.AsReadOnly(images.Distinct(StringComparer.Ordinal).ToArray()),
            Labels = Array.AsReadOnly(labels),
            GameVersions = Array.AsReadOnly(Values(value, "minecraft_versions", item => Plain(Text(item, "name")))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),
            CreatedAt = Date(value, "created_at") ?? Date(value, "publish_date"),
            UpdatedAt = Date(value, "updated_at") ?? Date(value, "update_date"),
            DownloadCount = Math.Max(0, Number(value, "download_count") ?? Number(value, "downloadCount") ?? 0),
            DescriptionHtml = Text(value, "description"),
            InstallationHtml = Text(value, "installation"),
            Downloads = Downloads(value),
            WebsiteUrl = "https://mcpedl.com/" + Uri.EscapeDataString(slug) + "/",
            TypeId = Number(value, "type_id") is { } type && type is >= 0 and <= int.MaxValue ? (int)type : null,
            Source = Plain(Text(value, "source")),
            CurseForgeUrl = McpedlUrlHelper.NormalizeLink(Text(value, "cf_link"))
        };
    }

    private static IReadOnlyList<McpedlDownload> Downloads(JsonElement project)
    {
        var downloads = Optional(project, "downloads", JsonValueKind.Array);
        if (downloads.ValueKind == JsonValueKind.Undefined) return Array.Empty<McpedlDownload>();
        var items = new List<McpedlDownload>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in downloads.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw Schema("downloads must contain objects.");
            var url = McpedlUrlHelper.NormalizeLink(Text(item, "file"));
            if (url.Length == 0) continue;
            var direct = McpedlUrlHelper.IsDirectDownload(new Uri(url));
            var type = Number(item, "type");
            var external = type is 3 or 4 || !direct;
            var urlName = Uri.UnescapeDataString(new Uri(url).AbsolutePath.Split('/').LastOrDefault() ?? string.Empty);
            var name = McpedlUrlHelper.SafeFileName(FirstPlain(Text(item, "name"), urlName, Text(item, "display_name"), "download"));
            if (direct && !new[] { ".mcpack", ".mcaddon", ".mcworld", ".mctemplate", ".zip" }
                    .Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
                name = McpedlUrlHelper.SafeFileName(urlName, name);
            var download = new McpedlDownload
            {
                Name = name,
                DisplayName = FirstPlain(Text(item, "display_name"), Text(item, "name"), name),
                Url = url,
                Date = Date(item, "fileDate"),
                IsExternal = external,
                IsInstallable = !external && direct,
                FileSize = Number(item, "fileSize") ?? Number(item, "file_size")
            };
            if (!positions.TryGetValue(url, out var index))
            {
                positions.Add(url, items.Count);
                items.Add(download);
            }
            else
            {
                // One URL is one download. Never collapse different URLs that happen to have the same name.
                // A browser-only duplicate wins conservatively over an installable duplicate.
                var existing = items[index];
                items[index] = existing with
                {
                    Date = existing.Date ?? download.Date,
                    FileSize = existing.FileSize ?? download.FileSize,
                    IsExternal = existing.IsExternal || download.IsExternal,
                    IsInstallable = existing.IsInstallable && download.IsInstallable
                };
            }
        }
        return items.AsReadOnly();
    }

    private static IEnumerable<string> Values(JsonElement value, string field, Func<JsonElement, string> convert)
    {
        var array = Optional(value, field, JsonValueKind.Array);
        if (array.ValueKind == JsonValueKind.Undefined) yield break;
        foreach (var item in array.EnumerateArray())
        {
            var text = convert(item);
            if (text.Length > 0) yield return text;
        }
    }

    private static string FirstPlain(params string[] values) => values.Select(Plain).FirstOrDefault(s => s.Length > 0) ?? string.Empty;

    internal static string Plain(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        // Decode before parsing too, so entity-encoded tags cannot become markup after plain-text conversion.
        var document = new HtmlDocument();
        document.LoadHtml(WebUtility.HtmlDecode(input));
        foreach (var node in document.DocumentNode.SelectNodes("//script|//style|//noscript|//comment()") ?? Enumerable.Empty<HtmlNode>())
            node.Remove();
        var text = WebUtility.HtmlDecode(document.DocumentNode.InnerText);
        return string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static JsonElement Required(JsonElement value, string name, JsonValueKind kind)
    {
        var result = Optional(value, name, kind);
        if (result.ValueKind == JsonValueKind.Undefined) throw Schema($"Missing required field '{name}'.");
        return result;
    }

    private static JsonElement Optional(JsonElement value, string name, JsonValueKind kind)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return default;
        if (value.ValueKind != JsonValueKind.Object) throw Schema($"Expected an object for field '{name}'.");
        if (!value.TryGetProperty(name, out var result) || result.ValueKind == JsonValueKind.Null) return default;
        if (result.ValueKind != kind) throw Schema($"Field '{name}' must be {kind}.");
        return result;
    }

    private static string Text(JsonElement value, string name)
    {
        var text = Optional(value, name, JsonValueKind.String);
        return text.ValueKind == JsonValueKind.String ? text.GetString() ?? string.Empty : string.Empty;
    }

    private static long? Number(JsonElement value, string name)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return null;
        if (value.ValueKind != JsonValueKind.Object) throw Schema($"Expected an object for field '{name}'.");
        if (!value.TryGetProperty(name, out var number) || number.ValueKind == JsonValueKind.Null) return null;
        if (number.ValueKind == JsonValueKind.Number && number.TryGetInt64(out var integer)) return integer;
        if (number.ValueKind == JsonValueKind.String && long.TryParse(number.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out integer)) return integer;
        throw Schema($"Field '{name}' must be an integer.");
    }

    private static int RequiredInt(JsonElement value, string name, int minimum)
    {
        var number = Number(value, name);
        if (number is null || number < minimum || number > int.MaxValue) throw Schema($"Invalid pagination field '{name}'.");
        return (int)number.Value;
    }

    private static DateTimeOffset? Date(JsonElement value, string name)
    {
        var text = Text(value, name);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
    }

    private static JsonException Schema(string message) => new("Invalid MCPEDL API response: " + message);
}
