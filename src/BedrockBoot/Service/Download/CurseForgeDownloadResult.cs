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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Info.Download;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.ResourcePack.CurseForge;
using BedrockBoot.Standard.Interface.Download;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.TaskItem;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Service.Download;

public class CurseForgeDownloadResult : IDownloadResult
{
    public CurseForgeDownloadResult(SearchResultItemInfo searchResultItemInfo)
    {
        SearchInfo = searchResultItemInfo;
    }

    public SearchResultItemInfo SearchInfo { get; set; }
    private static I18nManager i18n => I18nManager.Instance;
    public bool IsHasManyFiles { get; } = true;

    public async Task<string?> GetDescriptionHtml()
    {
        var apiClient = new CurseForgeApiClient(GlobalKeys.CurseForgeApiKey);
        return await apiClient.GetModDescriptionAsync(int.Parse(SearchInfo.Id));
    }

    public async Task<List<Control>?> DescriptionControls()
    {
        var descriptionHtml = await GetDescriptionHtml();

        if (!string.IsNullOrEmpty(descriptionHtml))
        {
            Uri.TryCreate(SearchInfo.SourceWebsite, UriKind.Absolute, out var document);
            var controls = HtmlToControlConverter.ConvertHtmlToControls(descriptionHtml, document ?? new Uri("https://www.curseforge.com/"));
            return controls;
        }

        return null;
    }

    public async Task<uint> GetDownloadCount() => SearchInfo.DownloadCount;
    public async Task<bool> IsInstalled() => false;
    public Task Install() => throw new System.NotImplementedException();
    public Task ReInstall() => throw new System.NotImplementedException();
    public void Delete() => throw new System.NotImplementedException();

    public async Task<List<ResourceFileInfo>> GetFiles()
    {
        var files = await new CurseForgeApiClient(GlobalKeys.CurseForgeApiKey)
            .GetModFilesAsync(int.Parse(SearchInfo.Id));

        return files.Data.Select(x => new ResourceFileInfo()
        {
            FileName = x.FileName,
            DisplayName = x.DisplayName,
            Description = x.FileDate.ToString("yyyy-MM-dd HH:mm:ss"),
            ReleaseType = x.ReleaseType,
            DownloadCount = x.DownloadCount,
            GameVersions = x.SortableGameVersions
                .OrderByDescending(version => version.GameVersionReleaseDate)
                .Select(version => version.GameVersionName)
                .ToList(),
            Version = string.Join('.', x.GameVersions),
            FileSize = (uint)x.FileLength,
            IsEnableSaveAs = true,
            OnDownload = async (s) =>
            {
                var folderIndex = await DownloadPrerequisites.RequireInstalledGameAsync();
                if (folderIndex == null) return;

                var dialog = new DialogChooseGameContent(folderIndex);

                DialogHost.Show(new DialogInfo
                {
                    Content = dialog,
                    Title = i18n["Download.CurseForge.InstallTo.Title"],
                    CloseButtonText = I18nManager.Instance["Shared.Action.Download"],
                    SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
                    CloseAction = () =>
                    {
                        var conf = dialog.VersionConfig;
                        if (conf == null) return;

                        GlobalModel.MainWindow.CloseDraw();

                        var tempFilePath = Path.Combine(PathsList.TempPath, x.FileName);
                        TaskDownloadCurseForgeResourceItem.Download(x, tempFilePath, conf);
                    },
                });
            },
            OnSaveAs = async (s) =>
            {
                if (await DownloadPrerequisites.RequireInstalledGameAsync() == null) return;
                var topLevel = TopLevel.GetTopLevel(GlobalModel.MainWindow);
                if (topLevel == null) return;

                var extension = Path.GetExtension(x.FileName);
                if (string.IsNullOrEmpty(extension)) extension = ".mcpack";

                var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = i18n["Download.CurseForge.SaveAs.Title"],
                    SuggestedFileName = x.FileName,
                    FileTypeChoices = new[]
                    {
                        new FilePickerFileType(i18n["Download.CurseForge.FileType.Bedrock"])
                        {
                            Patterns = new[] { $"*{extension}" }
                        }
                    }
                });

                var localPath = file?.TryGetLocalPath();
                if (!string.IsNullOrEmpty(localPath))
                {
                    GlobalModel.MainWindow.CloseDraw();
                    TaskDownloadCurseForgeResourceItem.Download(x, localPath);
                }
            }
        }).ToList();
    }
}