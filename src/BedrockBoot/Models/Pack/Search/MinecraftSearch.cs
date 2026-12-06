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
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Enum.Search;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.DllMods;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Models.Pack.Game.Instance;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Views.DrawContent;
using BedrockLauncher.Core;

namespace BedrockBoot.Models.Pack.Search;

public class MinecraftSearch : ISearch
{
    private int _selectedGameTypeIndex;

    public SearchResourceType SearchType => SearchResourceType.Minecraft;

    public async Task<List<SearchResultItemInfo>> GetRecommendAsync(int count = 2)
    {
        var versions = await Task.Run(() => VersionHelper.GetVersions());
        var release = versions.Find(x => x.Type == MinecraftGameTypeVersion.Release);
        var preview = versions.Find(x => x.Type == MinecraftGameTypeVersion.Preview);
        var list = new List<SearchResultItemInfo>()
        {
            new()
            {
                Id = release.ID,
                Name = release.Key,
                DateUpdated = Convert.ToDateTime(release.Date),
                Labels = new List<string>
                {
                    I18nManager.Instance["Download.Game.Type.Release"],
                    release.BuildType.ToString()
                }
            },
            new()
            {
                Id = preview.ID,
                Name = preview.Key,
                DateUpdated = Convert.ToDateTime(preview.Date),
                Labels = new List<string>
                {
                    I18nManager.Instance["Download.Game.Type.Preview"],
                    preview.BuildType.ToString()
                }
            }
        };
        return list;
    }

    public void SetExtraParameter(object parameter)
    {
        if (parameter is int index)
            _selectedGameTypeIndex = index;
    }

    public Task<SearchResultPage> SearchPageAsync(string keyword, int page, int pageSize)
    {
        return Task.Run(() =>
        {
            MinecraftGameTypeVersion? selectedType = _selectedGameTypeIndex switch
            {
                0 => null,
                1 => MinecraftGameTypeVersion.Release,
                2 => MinecraftGameTypeVersion.Preview,
                3 => MinecraftGameTypeVersion.Beta,
                _ => null
            };
            var allVersions = VersionHelper.GetVersions()
                .Where(x => selectedType == null || x.Type == selectedType)
#if LINUX
                    .Where(x => x.BuildType == MinecraftBuildTypeVersion.GDK)
#endif
                .ToList();

            var filteredVersions = allVersions
                .Where(version => IsMinecraftMatch(version, keyword))
                .ToList();

            var inputParts = keyword.Split('.');
            if (inputParts.Length >= 2 && inputParts[0] == "1" && int.TryParse(inputParts[1], out int second) &&
                second >= 26)
            {
                inputParts = inputParts.Skip(1).ToArray();
            }

            int MatchCount(string version)
            {
                var parts = version.Split('.');
                int count = 0;
                int len = Math.Min(parts.Length, inputParts.Length);

                for (int i = 0; i < len; i++)
                {
                    if (parts[i] == inputParts[i])
                        count++;
                    else
                        break;
                }

                return count;
            }

            filteredVersions = string.IsNullOrWhiteSpace(keyword)
                ? filteredVersions
                    .OrderByDescending(x => Convert.ToDateTime(x.Date))
                    .ToList()
                : filteredVersions
                    .OrderByDescending(x => MatchCount(x.Key))
                    .ThenByDescending(x => Convert.ToDateTime(x.Date))
                    .ToList();

            var currentIndex = (page - 1) * pageSize;
            var currentPageVersions = filteredVersions
                .Skip(currentIndex)
                .Take(pageSize)
                .ToList();

            var items = new List<SearchResultItemInfo>();
            currentPageVersions.ForEach(i =>
            {
                var versionLabels = new List<string>
                {
                    I18nManager.Instance[i.Type switch
                    {
                        MinecraftGameTypeVersion.Release => "Download.Game.Type.Release",
                        MinecraftGameTypeVersion.Preview => "Download.Game.Type.Preview",
                        MinecraftGameTypeVersion.Beta => "Download.Game.Type.Beta",
                        _ => "Download.Game.Type.Release"
                    }],
                    i.BuildType.ToString()
                };
                
                var tags = new List<string>();
                foreach (var entry in LoadersManager.AllLoaders)
                {
                    if (!entry.AbleToInstall(i.ID)) continue;
                    tags.Add(entry.Create().LoaderName);
                }
                
                items.Add(new SearchResultItemInfo
                {
                    Name = i.Key,
                    Description = $"{i.ID}, {Convert.ToDateTime(i.Date):yyyy-MM-dd}",
                    VersionLabels = versionLabels,
                    HeaderLabels = tags,
                    IconUri = i.Type == MinecraftGameTypeVersion.Release
                        ? "avares://BedrockBoot/Assets/Icon/Logo/Grass.png"
                        : "avares://BedrockBoot/Assets/Icon/Logo/GrassScript.png",
                    OnClick = s =>
                    {
                        var installer = new InstanceInstaller(i);
                        installer.Install();
                        /*GlobalModel.MainWindow.OpenDraw(new DrawDownloadGameContent(i),
                            $"{I18nManager.Instance["Download.Action.DownloadGame"]} {i.Key}");*/
                    }
                });
            });

            return new SearchResultPage
            {
                Items = items,
                TotalCount = filteredVersions.Count
            };
        });
    }

    private bool IsMinecraftMatch(dynamic version, string keyword)
    {
        if (string.IsNullOrEmpty(keyword)) return true;

        keyword = keyword.Trim();

        var versionId = version.ID ?? string.Empty;
        var versionKey = version.Key ?? string.Empty;
        var buildType = version.BuildType?.ToString() ?? string.Empty;

        if (keyword.ToLower() == "uwp") return buildType == "UWP";
        else if (keyword.ToLower() == "gdk") return buildType == "GDK";

        if (keyword.StartsWith("1."))
        {
            if (versionId.StartsWith(keyword) || versionKey.StartsWith(keyword)) return true;
        }
        else if (versionId.Contains(keyword) || versionKey.Contains(keyword)) return true;

        var parts = keyword.Split('.');
        if (parts.Length == 4)
        {
            if (parts[0] == "1")
            {
                return ("." + versionKey + ".").Contains($".{parts[1]}.{parts[2]}.") && !versionKey.StartsWith("0.");
            }
        }
        else if (parts.Length == 3)
        {
            if (parts[0] != "1")
            {
                return ("." + versionKey + ".").Contains($".{parts[0]}.{parts[1]}.");
            }
        }

        return false;
    }
}