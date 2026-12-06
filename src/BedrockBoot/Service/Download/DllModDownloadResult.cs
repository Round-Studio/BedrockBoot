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
using Avalonia.Controls;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Info.Download;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Account.Github;
using BedrockBoot.Models.Pack.Plugin.Market;
using BedrockBoot.Models.Pack.Search;
using BedrockBoot.Standard.Interface.Download;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.TaskItem;
using Octokit;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Service.Download;

public class DllModDownloadResult : IDownloadResult
{
    public DllModDownloadResult(SearchResultItemInfo searchResultItemInfo)
    {
        SearchInfo = searchResultItemInfo;
    }

    public SearchResultItemInfo SearchInfo { get; set; }
    public bool IsHasManyFiles { get; } = true;

    public async Task<string?> GetDescriptionHtml()
    {
        return await MarketClient.GetReadmeHtml(SearchInfo.SourceWebsite.Split("/")[^2],
            SearchInfo.SourceWebsite.Split("/")[^1]);
    }

    public async Task<List<Control>?> DescriptionControls()
    {
        var html = await GetDescriptionHtml();
        return HtmlToControlConverter.ConvertHtmlToControls(html);
    }

    public async Task<uint> GetDownloadCount()
    {
        var releases = await GetReleases();
        var totalDownloads = releases.Sum(r => r.Assets.Sum(a => a.DownloadCount));
        return (uint)totalDownloads;
    }

    private async Task<IReadOnlyList<Release>> GetReleases()
    {
        var owner = SearchInfo.SourceWebsite.Split("/")[^2];
        var repo = SearchInfo.SourceWebsite.Split("/")[^1];

        try
        {
            return await GitHubApiClient.ExecuteAsync(c => c.Repository.Release.GetAll(owner, repo));
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"获取插件仓库信息失败：{ex}");
            throw;
        }
    }

    public async Task<bool> IsInstalled() => false;

    public Task Install() => throw new System.NotImplementedException();
    public Task ReInstall() => throw new System.NotImplementedException();
    public void Delete() => throw new System.NotImplementedException();

    public async Task<List<ResourceFileInfo>> GetFiles()
    {
        var result = new List<ResourceFileInfo>();
        var info = JsonSerializer.Deserialize<DllPackage>(SearchInfo.JsonData);
        var releases = await GetReleases();
        releases.ToList().ForEach(release =>
        {
            release.Assets.ToList().ForEach(asset =>
            {
                if ((bool)info?.Files.Keys.Contains(asset.Name))
                {
                    result.Add(new()
                    {
                        FileName = asset.Name,
                        FileSize = (uint)asset.Size,
                        Version = release.TagName,
                        VersionGroup = release.TagName,
                        OnDownload = async (s) =>
                        {
                            var folderIndex = await DownloadPrerequisites.RequireInstalledGameAsync();
                            if (folderIndex == null) return;

                            var chooseInstanceDialog = new DialogChooseGameContent(folderIndex);
                            DialogHost.Show(new()
                            {
                                Content = chooseInstanceDialog,
                                Title = I18nManager.Instance["Download.DllMod.ChooseInstance"],
                                CloseButtonText = I18nManager.Instance["Shared.Action.Download"],
                                SecondaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
                                CloseAction = () =>
                                {
                                    var conf = chooseInstanceDialog.VersionConfig;
                                    if (conf == null) return;
                                    var fileInfo = info?.Files[asset.Name];
                                    fileInfo?.Url = fileInfo.Url.Replace("{{tag}}", release.TagName);

                                    TaskDownloadDllModItem.Install(conf, fileInfo!);
                                }
                            });
                        }
                    });
                }
            });
        });

        return result;
    }
}