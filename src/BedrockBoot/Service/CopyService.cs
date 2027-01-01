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
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Search;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Search;
using BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Service;

public class CopyService
{
    private record ClipboardResult(ClipboardContentType ContentType, object? Data = null);
    private static int _shareRequestVersion;

    private static readonly Dictionary<string, SearchResourceType> PrefixToType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RC"] = SearchResourceType.ResourcePack,
        ["MP"] = SearchResourceType.Mcpedl,
        ["DM"] = SearchResourceType.DllMods,
        ["LI"] = SearchResourceType.LeviLaminaMods,
        ["PL"] = SearchResourceType.PluginPack,
    };

    private static readonly Dictionary<SearchResourceType, string> TypeToPrefix =
        PrefixToType.ToDictionary(kv => kv.Value, kv => kv.Key);

    public static async Task SetClipboard(string shareContent, SearchResultItemInfo searchResultItemInfo)
    {
        var clipboard = GetClipboard();
        if (clipboard == null) return;

        if (!TypeToPrefix.TryGetValue(searchResultItemInfo.ResourceType, out var typeStr))
            return;

        await clipboard.SetTextAsync($"{shareContent}\nID: {typeStr}-{searchResultItemInfo.Id}");
    }

    internal static async void PasteIntoSearchBox(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || e is not PastingFromClipboardEventArgs { Clipboard: { } clipboard }) return;
        e.Handled = true;
        try
        {
            var text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrEmpty(text)) return;

            // 单行输入框默认只粘贴首行，完整分享文本的资源码在末尾。
            if (text.Contains('\n') && ParseShareCode(text) is { } code)
                text = $"{TypeToPrefix[code.Type]}-{code.Id}";

            box.SelectedText = text;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取剪贴板失败: {ex.Message}");
        }
    }

    public static async Task HandleCopyAction()
    {
        var clipboard = GetClipboard();
        if (clipboard == null) return;

        try
        {
            var result = await GetClipboardContentType(clipboard);

            Console.WriteLine($@"读取剪切板：{result.ContentType}");

            switch (result.ContentType)
            {
                case ClipboardContentType.Files:
                    await HandleFilesAction((IEnumerable<string>)result.Data!);
                    break;

                case ClipboardContentType.CustomText:
                    var (id, type) = ((string, SearchResourceType))result.Data!;
                    await OpenSharedResourceAsync(id, type);
                    break;

                case ClipboardContentType.None:
                default:
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"调度异常: {ex.Message}");
        }
    }

    private static async Task<ClipboardResult> GetClipboardContentType(IClipboard clipboard)
    {
        var formats = await clipboard.GetDataFormatsAsync();

        if (formats.Contains(DataFormat.File))
        {
            var files = await GetClipboardFiles(clipboard);
            if (files != null && files.Any())
            {
                return new ClipboardResult(ClipboardContentType.Files, files);
            }
        }

        if (formats.Contains(DataFormat.Text))
        {
            var text = await clipboard.TryGetTextAsync();
            if (ParseShareCode(text) is { } code)
            {
                return new ClipboardResult(ClipboardContentType.CustomText, code);
            }
        }

        return new ClipboardResult(ClipboardContentType.None);
    }

    #region 具体的业务操作逻辑 (Action Handlers)

    private static async Task HandleFilesAction(IEnumerable<string> files)
    {
        var fileList = files.ToList();
        if (fileList.Count == 0) return;

        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Clipboard.Title"],
            Message = string.Format(I18nManager.Instance["CopyService.ReadFiles"], fileList.Count)
        });

        await Task.CompletedTask;
    }

    internal static async Task OpenSharedResourceAsync(string id, SearchResourceType type)
    {
        var version = ++_shareRequestVersion;
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["Search.Action.OpenSharedResource"],
            Message = string.Format(I18nManager.Instance["CopyService.RecognizedId"], type, id)
        });

        try
        {
            var resource = await SearchFactory.GetSearch(type).GetByIdAsync(id);
            if (version != _shareRequestVersion) return;

            if (resource != null)
                GlobalModel.MainWindow.OpenSharedResource(resource);
            else
                ShowLookupError(I18nManager.Instance["Import.Error.NotFound"]);
        }
        catch (Exception ex)
        {
            if (version == _shareRequestVersion) ShowLookupError(ex.Message);
        }
    }

    private static void ShowLookupError(string message) =>
        GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["CopyService.GetFailed"],
            Message = message
        });

    #endregion

    #region 辅助底层工具 (Helper Methods)

    private static async Task<IEnumerable<string>?> GetClipboardFiles(IClipboard clipboard)
    {
        var data = await clipboard.TryGetDataAsync();
        if (data == null) return null;

        var paths = new List<string>();
        foreach (var item in data.Items)
        {
            if (item.Formats.Contains(DataFormat.File))
            {
                var fileData = await item.TryGetRawAsync(DataFormat.File);
                if (fileData is IStorageFile storageFile)
                    paths.Add(storageFile.Path.LocalPath);
            }
        }

        return paths.Count > 0 ? paths : null;
    }

    internal static (string Id, SearchResourceType Type)? ParseShareCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var lines = Regex.Matches(
            text,
            @"^[ \t]*(?:ID:[ \t]*)?(?<prefix>[a-z]+)-(?<id>\S+)[ \t]*\r?$",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        foreach (Match line in lines)
            if (PrefixToType.TryGetValue(line.Groups["prefix"].Value, out var type))
                return (line.Groups["id"].Value, type);

        return ParseMcpedlLink(text);
    }

    internal static (string Id, SearchResourceType Type)? ParseMcpedlLink(string? text,
        bool allowCurseForge = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var line in text.Split('\n'))
        {
            var input = line.Trim();
            if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https")) continue;
            if (McpedlUrlHelper.TryGetSlug(input, allowCurseForge, out var slug))
                return (slug, SearchResourceType.Mcpedl);
        }
        return null;
    }

    private static IClipboard? GetClipboard() => TopLevel.GetTopLevel(GlobalModel.MainWindow)?.Clipboard;

    #endregion
}
