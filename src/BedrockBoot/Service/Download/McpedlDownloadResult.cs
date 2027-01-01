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
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Info.Download;
using BedrockBoot.Standard.Interface.Download;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.TaskItem;
using HtmlAgilityPack;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Service.Download;

public sealed class McpedlDownloadResult : IDownloadResult
{
    private readonly object _projectLock = new();
    private Task<McpedlProject>? _projectTask;
    private static I18nManager I18n => I18nManager.Instance;

    public McpedlDownloadResult(SearchResultItemInfo searchInfo) => SearchInfo = searchInfo;
    public SearchResultItemInfo SearchInfo { get; set; }
    public bool IsHasManyFiles => true;
    public IReadOnlyList<string> ProjectGameVersions { get; private set; } = Array.Empty<string>();

    private Task<McpedlProject> GetProjectAsync()
    {
        lock (_projectLock) return _projectTask ??= LoadProjectAsync();
    }

    private async Task<McpedlProject> LoadProjectAsync()
    {
        McpedlProject? project = null;
        if (!string.IsNullOrWhiteSpace(SearchInfo.JsonData))
        {
            try
            {
                project = JsonSerializer.Deserialize<McpedlProject>(SearchInfo.JsonData,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException) { }
        }
        // Search cards can contain only summary metadata. Details are cached for both tabs.
        if (project == null || (string.IsNullOrWhiteSpace(project.DescriptionHtml) &&
                                string.IsNullOrWhiteSpace(project.InstallationHtml) && project.Downloads.Count == 0))
            project = await McpedlApiClient.Shared.GetProjectAsync(project?.Slug ?? SearchInfo.Id);
        if (project == null) throw new InvalidOperationException(I18n["Download.Mcpedl.Unavailable"]);
        ProjectGameVersions = project.GameVersions;
        if (Uri.TryCreate(project.WebsiteUrl, UriKind.Absolute, out var website))
            SearchInfo.Images = project.Images.Select(image => ResolveImage(website, image))
                .Where(image => image != null).Select(image => image!).Distinct().ToList();
        return project;
    }

    public async Task<string?> GetDescriptionHtml()
    {
        var project = await GetProjectAsync();
        var html = project.DescriptionHtml;
        if (!string.IsNullOrWhiteSpace(project.InstallationHtml))
            html += "<h2>" + WebUtility.HtmlEncode(I18n["Download.Mcpedl.Installation"]) + "</h2>" + project.InstallationHtml;
        return html;
    }

    public async Task<List<Control>?> DescriptionControls()
    {
        var html = await GetDescriptionHtml();
        if (string.IsNullOrWhiteSpace(html)) return null;
        var project = await GetProjectAsync();
        var website = Uri.TryCreate(project.WebsiteUrl, UriKind.Absolute, out var uri)
            ? uri : new Uri("https://mcpedl.com/");
        // Parse only; never load a web view or execute author scripts.
        var document = new HtmlDocument();
        document.LoadHtml(html);
        foreach (var node in document.DocumentNode.Descendants()
                     .Where(node => node.Name is "script" or "style" or "iframe" or "object" or "embed").ToList())
            node.Remove();
        foreach (var image in document.DocumentNode.Descendants("img"))
        {
            var source = image.GetAttributeValue("src", "");
            if (string.IsNullOrWhiteSpace(source)) source = image.GetAttributeValue("data-src", "");
            image.SetAttributeValue("src", ResolveImage(website, HtmlEntity.DeEntitize(source)) ?? "");
        }
        return HtmlToControlConverter.ConvertHtmlToControls(document.DocumentNode.OuterHtml, website,
            source => ResolveImage(website, source));
    }

    private static string? ResolveImage(Uri website, string source) =>
        !string.IsNullOrWhiteSpace(source) && Uri.TryCreate(website, source, out var image) && image.Scheme is "http" or "https" &&
        string.IsNullOrEmpty(image.UserInfo) ? image.AbsoluteUri : null;

    public Task<uint> GetDownloadCount() => Task.FromResult(SearchInfo.DownloadCount);
    public Task<bool> IsInstalled() => Task.FromResult(false);
    public Task Install() => Task.CompletedTask;
    public Task ReInstall() => Task.CompletedTask;
    public void Delete() { }

    public async Task<List<ResourceFileInfo>> GetFiles()
    {
        var project = await GetProjectAsync();
        return project.Downloads.Select(download =>
        {
            var direct = !download.IsExternal && Uri.TryCreate(download.Url, UriKind.Absolute, out var uri) &&
                         McpedlUrlHelper.IsDirectDownload(uri);
            var name = McpedlUrlHelper.SafeFileName(download.Name);
            return new ResourceFileInfo
            {
                FileName = name,
                DisplayName = string.IsNullOrWhiteSpace(download.DisplayName) ? name : download.DisplayName,
                Description = download.Date?.ToLocalTime().ToString("yyyy-MM-dd"),
                FileSize = (uint)Math.Clamp(download.FileSize ?? 0, 0, uint.MaxValue),
                IsExternalDownload = !direct,
                IsEnableSaveAs = direct,
                DownloadActionLabel = I18n[!direct ? "Download.Mcpedl.OpenBrowser" :
                    CanInstall(download) ? "Download.Mcpedl.Install" : "Shared.Action.Save"],
                OnDownload = fileName => { _ = RunActionAsync(download, direct); },
                OnSaveAs = fileName => { _ = SaveAsAsync(download); }
            };
        }).ToList();
    }

    internal static bool CanInstall(McpedlDownload download) => download.IsInstallable &&
        Path.GetExtension(download.Name).ToLowerInvariant() is ".mcworld" or ".mcpack" or ".mcaddon" or ".mctemplate" or ".zip";

    private async Task RunActionAsync(McpedlDownload download, bool direct)
    {
        try
        {
            if (!direct)
            {
                if (!Uri.TryCreate(download.Url, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
                    throw new InvalidOperationException(I18n["Download.Mcpedl.Unavailable"]);
                var topLevel = TopLevel.GetTopLevel(GlobalModel.MainWindow);
                if (topLevel == null || !await topLevel.Launcher.LaunchUriAsync(uri))
                    throw new InvalidOperationException(I18n["Download.Mcpedl.OpenFailed"]);
                return;
            }
            if (!CanInstall(download))
            {
                await SaveAsAsync(download);
                return;
            }
            var folderIndex = await DownloadPrerequisites.RequireInstalledGameAsync();
            if (folderIndex == null) return;
            var dialog = new DialogChooseGameContent(folderIndex);
            DialogHost.Show(new DialogInfo
            {
                Content = dialog,
                Title = I18n["Download.Mcpedl.InstallTo"],
                CloseButtonText = I18n["Download.Mcpedl.Install"],
                SecondaryButtonText = I18n["MainWindow.Common.Cancel"],
                CloseAction = () =>
                {
                    // DialogHost CloseAction is synchronous: start a fully guarded task, never async void.
                    try
                    {
                        if (dialog.VersionConfig is not { } version) return;
                        GlobalModel.MainWindow.CloseDraw();
                        TaskDownloadMcpedlResourceItem.Download(download, version: version);
                    }
                    catch (Exception ex) { ResourceNotice.Failed(download.DisplayName, ex); }
                }
            });
        }
        catch (Exception ex) { ResourceNotice.Failed(download.DisplayName, ex); }
    }

    private async Task SaveAsAsync(McpedlDownload download)
    {
        try
        {
            if (download.IsExternal || !Uri.TryCreate(download.Url, UriKind.Absolute, out var uri) ||
                !McpedlUrlHelper.IsDirectDownload(uri)) return;
            var topLevel = TopLevel.GetTopLevel(GlobalModel.MainWindow);
            if (topLevel == null) return;
            var name = McpedlUrlHelper.SafeFileName(download.Name);
            var extension = Path.GetExtension(name);
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = I18n["Download.Mcpedl.SaveAs"],
                SuggestedFileName = name,
                FileTypeChoices = new[]
                {
                    new FilePickerFileType(I18n["Download.Mcpedl.FileType"])
                        { Patterns = new[] { string.IsNullOrEmpty(extension) ? "*" : "*" + extension } }
                }
            });
            if (file?.TryGetLocalPath() is not { Length: > 0 } path) return;
            GlobalModel.MainWindow.CloseDraw();
            TaskDownloadMcpedlResourceItem.Download(download, path);
        }
        catch (Exception ex) { ResourceNotice.Failed(download.DisplayName, ex); }
    }
}
