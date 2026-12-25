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
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.Pages.OtherPage.AboutPages;

public partial class AboutOpenSource : ISettingPage
{
    public AboutOpenSource()
    {
        InitializeComponent();

        // 面包屑导航国际化
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "AboutPage.Title", // "关于我们"
                ItemClickAction = _ => MainSettingPage.NavigateTo(new AboutPage())
            },
            new()
            {
                ItemName = "AboutPage.OpenSource.Title" // "第三方组件库"
            }
        };

        BuildLibraryList();
        InitializeFrameworkVersion();
    }

    private static I18nManager i18n => I18nManager.Instance;

    /// <summary>开源库条目：链接行任意条；许可证文案填 i18n 键（"key:" 前缀）或原文；许可证链接可选</summary>
    private sealed record OpenSourceLib(
        string Name,
        string[] Links,
        string? LicenseText = null,
        string? LicenseUrl = null);

    /// <summary>许可证 i18n 键集中在这里，避免散落各条目</summary>
    private const string LicenseKeyPrefix = "key:";

    private const string LicenseMit = LicenseKeyPrefix + "About.OpenSource.License.Mit";
    private const string LicenseGpl = LicenseKeyPrefix + "About.OpenSource.License.Gpl";
    private const string LicenseApache = LicenseKeyPrefix + "About.OpenSource.License.Apache";
    private const string LicenseBsd2 = "BSD 2-Clause Simplified License";

    /// <summary>
    ///     开源组件声明（数据驱动，改这里即可增删条目）。
    ///     顺序与旧静态 axaml 保持一致；无许可证信息的条目按上游未标注处理。
    /// </summary>
    private static readonly OpenSourceLib[] Libraries =
    {
        new("Avalonia", ["https://github.com/AvaloniaUI/Avalonia"], LicenseMit,
            "https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md"),
        new("OnePointUI.Avalonia", ["https://github.com/Round-Studio/OnePointUI.Avalonia"], LicenseMit,
            "https://github.com/Round-Studio/OnePointUI.Avalonia/blob/master/LICENSE"),
        new("Round.SDK", ["https://github.com/Round-Studio/Round.SDK"], LicenseGpl,
            "https://github.com/Round-Studio/Round.SDK/blob/master/LICENSE"),
        new("BedrockLauncher.Core", ["https://github.com/Round-Studio/BedrockLauncher.Core"], LicenseGpl,
            "https://github.com/Round-Studio/BedrockLauncher.Core/blob/2.0-main/LICENSE"),
        new("BedrockLauncher.Core.Linux", ["https://github.com/Round-Studio/BedrockLauncher.Core.Linux"], LicenseGpl,
            "https://github.com/Round-Studio/BedrockLauncher.Core.Linux/blob/master/LICENSE"),
        new("PaperConnect.Core", ["https://github.com/Round-Studio/PaperConnect"]),
        new("GravityCone", ["https://github.com/Tianpao/GravityCone"]),
        new("XUserLauncher.Core",
        [
            "https://github.com/BE-Community-Dev/xgameruntime",
            "https://www.nuget.org/packages/XUserLauncher.Core"
        ]),
        new("ResourcePackConvert", ["https://github.com/Round-Studio/ResourcePackConvert"], LicenseMit,
            "https://github.com/Round-Studio/ResourcePackConvert/blob/main/LICENSE"),
        new("PreLoadCpp", ["https://github.com/Round-Studio/PreLoadCpp"], LicenseGpl,
            "https://github.com/Round-Studio/PreLoadCpp/blob/main/LICENSE"),
        new("PeNet",
        [
            "https://github.com/secana/PeNet",
            "https://github.com/Round-Studio/PeNet"
        ], LicenseApache, "https://github.com/secana/PeNet/blob/master/LICENSE"),
        new("SkiaSharp", ["https://github.com/mono/SkiaSharp"], LicenseApache,
            "https://github.com/mono/SkiaSharp/blob/main/LICENSE.md"),
        new("LiteSkinViewer",
        [
            "https://github.com/YangSpring429/LiteSkinViewer",
            "fork: https://github.com/Round-Studio/LiteSkinViewer"
        ], LicenseMit, "https://github.com/YangSpring429/LiteSkinViewer/blob/master/LICENSE.txt"),
        new("Octokit", ["https://github.com/octokit/octokit.net"], LicenseMit,
            "https://github.com/octokit/octokit.net/blob/main/LICENSE.txt"),
        new("HtmlAgilityPack", ["https://github.com/zzzprojects/html-agility-pack"], LicenseMit,
            "https://github.com/zzzprojects/html-agility-pack/blob/master/LICENSE"),
        new("Markdig", ["https://github.com/xoofx/markdig"], LicenseBsd2,
            "https://github.com/xoofx/markdig/blob/main/license.txt"),
        new("ZstdSharp.Port", ["https://github.com/oleg-st/ZstdSharp"], LicenseMit,
            "https://github.com/oleg-st/ZstdSharp/blob/master/LICENSE"),
        new("Tomlyn", ["https://github.com/xoofx/Tomlyn"], LicenseBsd2,
            "https://github.com/xoofx/Tomlyn/blob/main/license.txt"),
        new("Interop.IWshRuntimeLibrary", ["https://www.nuget.org/packages/Interop.IWshRuntimeLibrary"]),
        new("vkd3d-proton", ["https://github.com/HansKristian-Work/vkd3d-proton"], "GNU Lesser General Public License v2.1",
            "https://github.com/HansKristian-Work/vkd3d-proton/blob/master/LICENSE"),
    };

    /// <summary>按 Libraries 数据动态生成整页列表，替代原写死的 axaml</summary>
    private void BuildLibraryList()
    {
        for (var i = 0; i < Libraries.Length; i++)
        {
            var lib = Libraries[i];

            // 名称（首个条目上方多留一点与上一条的间距）
            LibListPanel.Children.Add(new TextBlock
            {
                Text = lib.Name,
                FontSize = 22,
                FontWeight = FontWeight.Bold,
                Margin = new Thickness(5, i == 0 ? 20 : 20, 5, 8)
            });

            // Avalonia 条目下挂框架版本行（原 axaml 的命名控件）
            if (lib.Name == "Avalonia")
            {
                AvaloniaVersion = new TextBlock { Margin = new Thickness(5, 5, 0, 0) };
                LibListPanel.Children.Add(AvaloniaVersion);
            }

            // 链接行（fork: 前缀等原文直出）
            foreach (var link in lib.Links)
                LibListPanel.Children.Add(new TextBlock
                {
                    Text = $"({link})",
                    Margin = new Thickness(5, 0, 5, 0),
                    TextWrapping = TextWrapping.Wrap
                });

            // 许可证行：i18n 键走 GetResourceObservable（切语言跟随），原文直出
            if (lib.LicenseText != null)
            {
                var license = new TextBlock
                {
                    FontSize = 9,
                    Margin = new Thickness(5, 0, 5, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                if (lib.LicenseText.StartsWith(LicenseKeyPrefix, StringComparison.Ordinal))
                {
                    var key = lib.LicenseText[LicenseKeyPrefix.Length..];
                    license.Bind(TextBlock.TextProperty, license.GetResourceObservable(key));
                }
                else
                {
                    license.Text = lib.LicenseText;
                }

                LibListPanel.Children.Add(license);
            }

            // 许可证文件链接
            if (lib.LicenseUrl != null)
                LibListPanel.Children.Add(new TextBlock
                {
                    Text = $"({lib.LicenseUrl})",
                    FontSize = 9,
                    Margin = new Thickness(5, 0, 5, 0),
                    TextWrapping = TextWrapping.Wrap
                });
        }
    }

    /// <summary>
    ///     获取并显示核心框架版本
    /// </summary>
    private void InitializeFrameworkVersion()
    {
        try
        {
            var type = typeof(AppBuilder);
            var assembly = type.Assembly;
            var version = assembly.GetName().Version;

            // 使用国际化前缀，例如 "版本 11.0.0" 或 "Version 11.0.0"
            AvaloniaVersion!.Text = $"{i18n["AboutPage.OpenSource.VersionPrefix"]} {version}";
        }
        catch (Exception)
        {
            AvaloniaVersion!.Text = "Unknown";
        }
    }

    private TextBlock? AvaloniaVersion;
}