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

namespace BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;

/// <summary>A normalized MCPEDL project; HTML fields are untrusted display content, not executable markup.</summary>
public sealed record McpedlProject
{
    public string Slug { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string IconUrl { get; init; } = string.Empty;
    public IReadOnlyList<string> Authors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Images { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Labels { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> GameVersions { get; init; } = Array.Empty<string>();
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public long DownloadCount { get; init; }
    public string DescriptionHtml { get; init; } = string.Empty;
    public string InstallationHtml { get; init; } = string.Empty;
    public IReadOnlyList<McpedlDownload> Downloads { get; init; } = Array.Empty<McpedlDownload>();
    public string WebsiteUrl { get; init; } = string.Empty;
    public int? TypeId { get; init; }
    public string Source { get; init; } = string.Empty;
    public string CurseForgeUrl { get; init; } = string.Empty;
}

public sealed record McpedlDownload
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public DateTimeOffset? Date { get; init; }
    public bool IsExternal { get; init; }
    public bool IsInstallable { get; init; }
    public long? FileSize { get; init; }
}

/// <summary>Pagination is one-based, in the caller's requested page size (not the API's fixed 20).</summary>
public sealed record McpedlSearchPage
{
    public IReadOnlyList<McpedlProject> Results { get; init; } = Array.Empty<McpedlProject>();
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int PageCount { get; init; }
    public bool HasNextPage => Page < PageCount;
}
