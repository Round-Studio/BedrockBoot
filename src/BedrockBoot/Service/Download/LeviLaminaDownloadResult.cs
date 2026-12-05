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
using BedrockBoot.Localization;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Info.Download;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Standard.Interface.Download;
using BedrockBoot.Views.DialogContent.Loader.LeviLamina;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Service.Download;

public class LeviLaminaDownloadResult : IDownloadResult
{
    private readonly LeviModEntry _entry;

    public LeviLaminaDownloadResult(SearchResultItemInfo searchResultItemInfo)
    {
        SearchInfo = searchResultItemInfo;

        try
        {
            _entry = JsonSerializer.Deserialize<LeviModEntry>(searchResultItemInfo.JsonData);
        }
        catch
        {
            _entry = null;
        }
    }

    public SearchResultItemInfo SearchInfo { get; set; }
    public bool IsHasManyFiles { get; } = true;

    public async Task<string?> GetDescriptionHtml()
    {
        var detail = await GetDetailAsync();
        var readme = PickReadme(detail?.Readmes);
        return readme?.Text;
    }

    public async Task<List<Control>?> DescriptionControls()
    {
        var detail = await GetDetailAsync();
        var readme = PickReadme(detail?.Readmes);
        var revision = string.IsNullOrWhiteSpace(detail?.Latest?.Version) ? "HEAD" : "v" + detail.Latest.Version;
        Uri.TryCreate($"{detail?.Repository}/blob/{Uri.EscapeDataString(revision)}/", UriKind.Absolute, out var root);
        Uri.TryCreate(root, readme?.File ?? "README.md", out var document);
        return HtmlToControlConverter.ConvertHtmlToControls(readme?.Text, document,
            src => ResolveReadmeImage(src, detail?.Repository, readme?.File, detail?.Latest?.Version), root);
    }

    internal static string? ResolveReadmeImage(string source, string? repository, string? readmeFile, string? version)
    {
        source = source.Trim();
        if (source.Length == 0 || source.StartsWith('#')) return null;
        if (source.StartsWith("//", StringComparison.Ordinal)) source = "https:" + source;

        if (!source.StartsWith('/') && Uri.TryCreate(source, UriKind.Absolute, out var absolute))
        {
            if (absolute.Scheme is not ("http" or "https")) return null;
            var path = absolute.AbsolutePath.Split('/', 4, StringSplitOptions.RemoveEmptyEntries);
            if (absolute.Host == "github.com" && path.Length == 4 && path[2] is "blob" or "raw")
                return $"https://raw.githubusercontent.com/{path[0]}/{path[1]}/{path[3]}{absolute.Query}";
            return absolute.AbsoluteUri;
        }

        if (!Uri.TryCreate(repository, UriKind.Absolute, out var repo) || repo.Host != "github.com")
            return null;

        var revision = string.IsNullOrWhiteSpace(version) ? "HEAD" : "v" + Uri.EscapeDataString(version);
        var root = new Uri($"https://raw.githubusercontent.com/{repo.AbsolutePath.Trim('/')}/{revision}/");
        if (!Uri.TryCreate(root, readmeFile?.TrimStart('/') ?? "", out var document)) return null;
        var anchor = source.StartsWith('/') ? root : document;
        return Uri.TryCreate(anchor, source.TrimStart('/'), out var image) && root.IsBaseOf(image)
            ? image.AbsoluteUri
            : null;
    }

    // 索引里自带全量下载计数，无需再请求 GitHub Releases
    public Task<uint> GetDownloadCount()
    {
        return Task.FromResult((uint)Math.Max(0, _entry?.Downloads ?? 0));
    }

    public Task<bool> IsInstalled() => Task.FromResult(false);

    public Task Install() => throw new System.NotImplementedException();
    public Task ReInstall() => throw new System.NotImplementedException();
    public void Delete() => throw new System.NotImplementedException();

    public async Task<List<ResourceFileInfo>> GetFiles()
    {
        var detail = await GetDetailAsync();

        var files = new List<ResourceFileInfo>();
        foreach (var version in detail?.Versions ?? new List<LeviModVersion>())
        {
            // 只列出带客户端变体的版本；变体标签即 tooth 标签（client / client_lua / 空标签…）
            var label = LeviModsSource.SelectClientVariantLabel(version);
            if (label == null) continue;

            var asset = LeviModsSource.GetVariantAsset(version, label);

            // 按「Minecraft x.y.z / LeviLamina a.b.c」分组：LL 约束解析成具体版本，MC 版本取自该 LL 版本的 bds 依赖
            var llSpec = LeviModsSource.GetLeviLaminaSpec(asset);
            var (llVersion, mcVersion) = await LeviModsSource.ResolveTargetVersionAsync(llSpec);

            string groupKey = null;
            string groupTitle = null;
            string groupSubtitle = null;
            if (!string.IsNullOrEmpty(llVersion))
            {
                groupSubtitle = $"LeviLamina {llVersion}";
                groupTitle = string.IsNullOrEmpty(mcVersion) ? groupSubtitle : $"Minecraft {mcVersion}";
                groupKey = $"{groupTitle}|{groupSubtitle}";
            }
            else
            {
                // 无 LL 依赖声明的远古版本归入兜底分组（ResultFiles 对该键默认折叠）
                groupTitle = I18nManager.Instance["Download.Result.Group.Unknown"];
                groupSubtitle = groupTitle;
                groupKey = "unknown";
            }

            files.Add(new ResourceFileInfo()
            {
                FileName = version.Version,
                Description = groupSubtitle,
                VersionGroup = groupKey,
                GroupKey = groupKey,
                GroupTitle = groupTitle,
                GroupSubtitle = groupSubtitle,
                IsPrerelease = version.Prerelease,
                OnDownload = (s) =>
                {
                    OpenInstallDialog(version, label);
                }
            });
        }

        return files;
    }

    private void OpenInstallDialog(LeviModVersion version, string label)
    {
        var chooseInstanceDialog = new DialogChooseLeviLaminaModInstallInstanceContent(_entry, version, label);
        DialogHost.Show(new()
        {
            Title = string.Format(I18nManager.Instance["LeviLamina.Search.Install"], SearchInfo.Name, version.Version),
            Content = chooseInstanceDialog,
            CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () =>
            {
                var installer = new LeviLaminaModsInstaller(_entry, version, label);
                installer.Install(chooseInstanceDialog.SavePath);
            }
        });
    }

    private Task<LeviModDetail> GetDetailAsync()
    {
        var modId = _entry?.Id ?? SearchInfo?.Id;
        return LeviModsSource.GetModDetailAsync(modId);
    }

    private static string ReadmeLanguage(string culture) => culture.Replace('_', '-').ToLowerInvariant() switch
    {
        "zh-cn" or "zh-sg" or "zh-hans" or "zh" => "zh-Hans",
        "zh-tw" or "zh-hk" or "zh-mo" or "zh-hant" or "yue-hk" => "zh-Hant",
        var tag => tag.Split('-')[0]
    };

    internal static Uri LocalizeWebsite(Uri uri)
    {
        if (uri.Host != "levimc.org" || !uri.AbsolutePath.StartsWith("/mods/", StringComparison.Ordinal))
            return uri;

        var language = ReadmeLanguage(Localizer.Culture);
        return language is "zh-Hans" or "zh-Hant"
            ? new UriBuilder(uri) { Path = "/" + language + uri.AbsolutePath }.Uri
            : uri;
    }

    private static LeviReadme? PickReadme(List<LeviReadme>? readmes)
    {
        if (readmes == null) return null;
        var available = readmes.Where(r => !string.IsNullOrWhiteSpace(r.Text)).ToList();
        var language = ReadmeLanguage(Localizer.Culture);
        string[] preferences = language switch
        {
            "zh-Hans" => ["zh-Hans", "zh-Hant", "en"],
            "zh-Hant" => ["zh-Hant", "zh-Hans", "en"],
            _ => [language, "en"]
        };

        foreach (var preference in preferences)
        {
            var match = available.FirstOrDefault(r => r.Lang != null && ReadmeLanguage(r.Lang) == preference);
            if (match != null) return match;
        }
        return available.FirstOrDefault();
    }
}
