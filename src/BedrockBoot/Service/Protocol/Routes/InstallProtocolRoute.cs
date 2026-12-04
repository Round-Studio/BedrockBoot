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
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Views.DialogContent.Loader.LeviLamina;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Service.Protocol.Routes;

/// <summary>
///     bedrockboot://install/github.com/LiteLDev/Arke?version=0.1.9
///     安装 LeviLamina 模组：路径段重组即模组 id（levimc.org 的 tooth 标识），
///     version 查询参数指定目标版本（缺省取最新版本）。
///     交互与下载页一致：弹 DialogHost 选目标实例后走任务项安装。
/// </summary>
public class InstallProtocolRoute : IProtocolRoute
{
    public string RouteName => "install";

    public async Task ExecuteAsync(string[] segments, IReadOnlyDictionary<string, string> queryParams)
    {
        // segments = ["github.com", "LiteLDev", "Arke"] → 模组 id "github.com/LiteLDev/Arke"
        var modId = string.Join("/", segments);
        if (string.IsNullOrWhiteSpace(modId))
        {
            Console.WriteLine(@"协议 install 路由未携带模组 id");
            return;
        }

        var versionSpec = queryParams.TryGetValue("version", out var ver) ? ver : null;

        try
        {
            var detail = await LeviModsSource.GetModDetailAsync(modId);
            if (detail == null)
            {
                Console.WriteLine($@"协议安装失败，模组不存在: {modId}");
                ShowErrorNotice(modId, string.Format(I18nManager.Instance["LeviLamina.Search.Install"], modId, versionSpec));
                return;
            }

            var version = ResolveVersion(detail, versionSpec);
            if (version == null)
            {
                Console.WriteLine($@"协议安装失败，未找到匹配版本: {modId} {versionSpec}");
                ShowErrorNotice(modId, string.Format(I18nManager.Instance["LeviLamina.Search.Install"], detail.Name, versionSpec));
                return;
            }

            // 与下载页 GetFiles 相同的过滤：只安装带客户端变体的版本
            var label = LeviModsSource.SelectClientVariantLabel(version);
            if (label == null)
            {
                Console.WriteLine($@"协议安装失败，版本无客户端变体: {modId} {version.Version}");
                ShowErrorNotice(modId, string.Format(I18nManager.Instance["LeviLamina.Search.Install"], detail.Name, version.Version));
                return;
            }

            OpenInstallDialog(detail, version, label);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"协议安装解析失败: {modId} - {ex.Message}");
            ShowErrorNotice(modId, ex.Message);
        }
    }

    /// <summary>
    ///     解析目标版本：显式版本用 LeviVersionSpec 精确匹配；缺省取最新版本。
    /// </summary>
    private static LeviModVersion ResolveVersion(LeviModDetail detail, string versionSpec)
    {
        var versions = detail.Versions ?? new List<LeviModVersion>();
        if (versions.Count == 0)
            return null;

        if (string.IsNullOrWhiteSpace(versionSpec) || versionSpec.Trim() == "*")
            return versions.FirstOrDefault(v => !v.Prerelease) ?? versions.First();

        var best = LeviVersionSpec.SelectBest(versions.Select(v => v.Version), versionSpec);
        return versions.FirstOrDefault(v => string.Equals(v.Version, best, StringComparison.Ordinal));
    }

    /// <summary>
    ///     弹框选目标实例，确认后走与下载页完全相同的安装入口。
    ///     调用时机已在 UI 线程（Dispatch 由 Dispatcher.UIThread.Post 投递，网络 await 后上下文不变）。
    /// </summary>
    private static void OpenInstallDialog(LeviModDetail detail, LeviModVersion version, string label)
    {
        var chooseInstanceDialog = new DialogChooseLeviLaminaModInstallInstanceContent(detail, version, label);
        DialogHost.Show(new()
        {
            Title = string.Format(I18nManager.Instance["LeviLamina.Search.Install"], detail.Name, version.Version),
            Content = chooseInstanceDialog,
            CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () =>
            {
                var installer = new LeviLaminaModsInstaller(detail, version, label);
                installer.Install(chooseInstanceDialog.SavePath);
            }
        });
    }

    private static void ShowErrorNotice(string modId, string message)
    {
        Models.Global.GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance["MainWindow.Dialog.Error.Title"],
            Message = $"{modId}: {message}"
        });
    }
}
