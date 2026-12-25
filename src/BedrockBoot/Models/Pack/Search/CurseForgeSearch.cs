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
using BedrockBoot.Models.Translate;
using System.Text.Json;
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack.CurseForge;
using BedrockBoot.Standard.Enum.Search;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.ResourcePack.CurseForge;
using BedrockBoot.Models.Pack.Search;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Pages.DownloadPage;
using BedrockBoot.Views.Pages.DownloadPage.ResultSubPage;

namespace BedrockBoot.Models.Pack.Search
{
    public class CurseForgeSearch : ISearch
    {
        private readonly CurseForgeApiClient _apiClient;
        private readonly CurseForgePager _pager;
        private CurseForgeSearchFilter _filter = new(null, null);
        private readonly bool _enableFuzzySearch;

        public sealed record CurseForgeSearchFilter(int? ClassId, int? CategoryId);

        private static readonly Dictionary<int, string> ClassTranslationContexts = new()
        {
            [4984] = "Addons",
            [6913] = "Maps",
            [6929] = "TexturePacks",
            [6940] = "Scripts",
            [6925] = "Skins"
        };

        public static string TranslateCategory(CurseForgeResponse.Category category, int? classId = null)
        {
            var categoryClassId = category.ClassId > 0 ? category.ClassId : classId;
            if (categoryClassId == null || !ClassTranslationContexts.TryGetValue(categoryClassId.Value, out var context))
                return category.Name;

            //if (category.Name.Contains("3D Packs", StringComparison.OrdinalIgnoreCase))
            //    Console.WriteLine($"[CurseForge] TAG 原始名称: '{category.Name}' (Length={category.Name.Length})");

            var categoryName = category.Name.Trim();
            var translationName = categoryName.Equals("l 3D Packs", StringComparison.OrdinalIgnoreCase)
                ? "3D Packs"
                : categoryName;
            var key = $"CurseForge.Tag.{context}.{translationName}";
            if (Avalonia.Application.Current!.Resources.TryGetResource(key, null, out var value) && value is string text)
                return text;

            Console.WriteLine($"[CurseForge] 未找到 TAG 翻译: classId={categoryClassId}, name='{category.Name}', key='{key}'");
            return category.Name;
        }

        public async Task<List<SearchResultItemInfo>> GetRecommendAsync(int count = 3)
        {
            var result = await _apiClient.GetFeaturedModsAsync();
            McimSummaryTranslator.Start(result.Data.Featured);
            return result.Data.Featured.Select(ToSearchResult).ToList();
        }

        public async Task<SearchResultItemInfo?> GetByIdAsync(string id)
        {
            if (!int.TryParse(id, out var modId) || modId <= 0)
                throw new FormatException(string.Format(I18nManager.Instance["CopyService.ParseCurseForgeFailed"], id));

            var mod = await _apiClient.GetModDetailsAsync(modId);
            if (mod == null) return null;
            McimSummaryTranslator.Start([mod]);
            return ToSearchResult(mod);
        }

        internal static SearchResultItemInfo ToSearchResult(CurseForgeResponse.ModData mod)
        {
            var item = new SearchResultItemInfo
            {
                Name = mod.Name,
                Id = mod.Id.ToString(),
                Description = mod.Summary,
                SummaryTranslation = mod.SummaryTranslation,
                DateUpdated = mod.DateReleased,
                DateCreated = mod.DateCreated,
                Authors = mod.Authors?.Select(author => author.Name).ToList() ?? [],
                DownloadCount = (uint)mod.DownloadCount,
                IconUri = mod.Logo?.Url ?? string.Empty,
                Labels = mod.Categories?.Select(category => TranslateCategory(category, mod.ClassId)).ToList() ?? [],
                Images = mod.Screenshots?.Select(image => image.Url).ToList(),
                SourceWebsite = mod.Links?.WebsiteUrl ?? string.Empty,
                JsonData = JsonSerializer.Serialize(mod),
                ResourceType = SearchResourceType.ResourcePack
            };
            item.OnClick = _ => DownloadRoot.Instance.NavigateTo(new ResultRoot(item));
            return item;
        }

        public SearchResourceType SearchType => SearchResourceType.ResourcePack;

        public CurseForgeSearch()
        {
            _apiClient = new CurseForgeApiClient(GlobalKeys.CurseForgeApiKey);
            _pager = new CurseForgePager((query, index, size) =>
                _apiClient.SearchModsAsync(query.Keyword, size, classId: query.ClassId,
                    index: index, categoryId: query.CategoryId), CurseForgeSearchCache.Shared);
            _enableFuzzySearch = Core.Global.GlobalModel.Config.Data.IsEnableFuzzySearch;
        }

        public void SetExtraParameter(object parameter)
        {
            if (parameter is CurseForgeSearchFilter filter)
                _filter = filter;
        }

        public async Task<SearchResultPage> SearchPageAsync(string keyword, int page, int pageSize)
        {
            var filter = _filter;
            var query = new CurseForgePager.Query(keyword, filter.ClassId, filter.CategoryId,
                Core.Global.GlobalModel.Config.Data.CurseForgeSourceIndex);
            var result = await _pager.GetPageAsync(query, page, pageSize);

            var matches = result.Items
                .Where(mod => IsResourcePackMatch(mod, keyword))
                .ToList();
            McimSummaryTranslator.StartSearch(matches);
            var items = matches.Select(ToSearchResult).ToList();

            return new SearchResultPage
            {
                Items = items,
                TotalCount = result.Total
            };
        }

        private bool IsResourcePackMatch(dynamic mod, string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return true;

            var modName = mod.Name ?? string.Empty;
            var modSummary = mod.Summary ?? string.Empty;
            var combinedText = $"{modName} {modSummary}".ToLower();

            if (!_enableFuzzySearch)
            {
                return combinedText.Contains(keyword.ToLower());
            }

            var keywordLower = keyword.ToLower();

            if (combinedText.Contains(keywordLower)) return true;

            if (FuzzyMatchHelper.IsFuzzyMatch(modName.ToLower(), keywordLower, 0.7)) return true;
            if (FuzzyMatchHelper.IsFuzzyMatch(modSummary.ToLower(), keywordLower, 0.6)) return true;

            if (mod.Authors != null)
            {
                foreach (var author in mod.Authors)
                {
                    var authorName = author.Name?.ToLower() ?? string.Empty;
                    if (FuzzyMatchHelper.IsFuzzyMatch(authorName, keywordLower, 0.7)) return true;
                    if (authorName.Contains(keywordLower)) return true;
                }
            }

            if (mod.Categories != null)
            {
                foreach (var category in mod.Categories)
                {
                    var categoryName = category.Name?.ToLower() ?? string.Empty;
                    if (FuzzyMatchHelper.IsFuzzyMatch(categoryName, keywordLower, 0.7)) return true;
                    if (categoryName.Contains(keywordLower)) return true;
                }
            }

            return false;
        }
    }
}
