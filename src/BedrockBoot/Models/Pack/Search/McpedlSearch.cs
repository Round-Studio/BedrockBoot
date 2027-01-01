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
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Enum.Search;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Pages.DownloadPage;
using BedrockBoot.Views.Pages.DownloadPage.ResultSubPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Models.Pack.Search;

public sealed class McpedlSearch : ISearch
{
    public sealed record McpedlSearchFilter(int? TypeId = null, string? Sort = "popularity_week");

    private McpedlSearchFilter _filter = new();
    private bool _isOpeningDetails;

    public SearchResourceType SearchType => SearchResourceType.Mcpedl;

    public void SetExtraParameter(object parameter)
    {
        if (parameter is McpedlSearchFilter filter)
            _filter = filter;
    }

    public async Task<SearchResultPage> SearchPageAsync(string keyword, int page, int pageSize)
    {
        var filter = _filter;
        var result = await McpedlApiClient.Shared.SearchAsync(keyword, page, pageSize, filter.TypeId,
            string.IsNullOrWhiteSpace(keyword) ? filter.Sort : null);
        return new SearchResultPage
        {
            Items = result.Results.Select(ToSearchResult).ToList(),
            TotalCount = result.Total
        };
    }

    public async Task<List<SearchResultItemInfo>> GetRecommendAsync(int count = 3)
    {
        if (count <= 0) return new List<SearchResultItemInfo>();
        var result = await McpedlApiClient.Shared.SearchAsync(string.Empty, 1, count, sort: "popularity_week");
        return result.Results.Take(count).Select(ToSearchResult).ToList();
    }

    public async Task<SearchResultItemInfo?> GetByIdAsync(string id)
    {
        if (!McpedlUrlHelper.TryGetSlug(id, false, out var slug))
            throw new FormatException("Invalid MCPEDL resource slug.");
        var project = await McpedlApiClient.Shared.GetProjectAsync(slug);
        return project == null ? null : ToSearchResult(project);
    }

    private SearchResultItemInfo ToSearchResult(McpedlProject project)
    {
        var item = new SearchResultItemInfo
        {
            ResourceType = SearchResourceType.Mcpedl,
            Id = project.Slug,
            Name = project.Title,
            Description = project.Summary,
            IconUri = project.IconUrl,
            Authors = project.Authors.ToList(),
            Images = project.Images.ToList(),
            Labels = project.Labels.ToList(),
            VersionTypeLabels = project.GameVersions.ToList(),
            DateCreated = project.CreatedAt?.UtcDateTime ?? default,
            DateUpdated = project.UpdatedAt?.UtcDateTime ?? project.CreatedAt?.UtcDateTime ?? default,
            DownloadCount = (uint)Math.Clamp(project.DownloadCount, 0L, uint.MaxValue),
            SourceWebsite = project.WebsiteUrl,
            JsonData = JsonSerializer.Serialize(project)
        };
        item.OnClick = ignored => { _ = OpenDetailsAsync(item.Id); };
        return item;
    }

    // Click delegates are synchronous. Keep all asynchronous work and failures inside this task.
    public async Task OpenDetailsAsync(string slug)
    {
        if (_isOpeningDetails) return;
        _isOpeningDetails = true;
        try
        {
            var item = await GetByIdAsync(slug);
            if (item == null) throw new InvalidOperationException("MCPEDL resource not found.");
            await Dispatcher.UIThread.InvokeAsync(() =>
                DownloadRoot.Instance.NavigateTo(new ResultRoot(item)));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MCPEDL] Loading resource details failed: {ex}");
            await Dispatcher.UIThread.InvokeAsync(() => DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["Download.Mcpedl.Error.Title"],
                Content = I18nManager.Instance["Download.Mcpedl.Error.Details"],
                CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
            }));
        }
        finally
        {
            _isOpeningDetails = false;
        }
    }
}
