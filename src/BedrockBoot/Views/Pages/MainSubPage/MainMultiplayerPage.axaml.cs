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
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Core.Models.Xbox;
using BedrockBoot.Models.Global;
using BedrockBoot.Views.Pages.MultiplayerPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Navigation;
using PaperConnect.Core.Enum;

namespace BedrockBoot.Views.Pages.MainSubPage;

public partial class MainMultiplayerPage : BedrockBootPage
{
    public static NavigationFrame NavigationFrame;

    public MainMultiplayerPage()
    {
        InitializeComponent();

        NavigationFrame = MainFrame;

        if (!File.Exists(Path.Combine(PathsList.EasyTierPath, "easytier-windows-x86_64", "easytier-core.exe")) ||
            !File.Exists(Path.Combine(PathsList.EasyTierPath, "easytier-windows-x86_64", "easytier-cli.exe")))
            MainFrame.NavigateTo(new MultiplayerDependenceDownload());
        else
            MainFrame.NavigateTo(new MultiplayerRoot());

        if (GlobalModel.ETPublicServer == null) GetETNodes();
        // 节点已获取但 Xbox 用户为空时仍需获取，否则后续创建/加入房间会空引用
        else if (GlobalModel.XboxUserInfo == null) GetXboxUser();

        if (GlobalModel.PaperConnectCore != null)
        {
            if (GlobalModel.PaperConnectCore.CoreType == CoreType.Server)
                Dispatcher.UIThread.Invoke(() =>
                    NavigationFrame.NavigateTo(new MultiplayerRoomHost()));

            if (GlobalModel.PaperConnectCore.CoreType == CoreType.Client)
                Dispatcher.UIThread.Invoke(() =>
                    NavigationFrame.NavigateTo(new MultiplayerRoomGuest()));
        }
    }

    private void GetETNodes()
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Multiplayer.Init.GetPeers"],
            Content = I18nManager.Instance["UI.Page.Multiplayer.FetchingPeers"]
        });
        Task.Run(async () =>
        {
            using var client = new HttpClient(LauncherHttp.CreateHandler());

            try
            {
                var url = "https://et-public-node.roundstudio.top/";
                var response = await client.GetAsync(url);
                response.EnsureSuccessStatusCode();
                var jsonResponse = await response.Content.ReadAsStringAsync();
                var nodeList = JsonSerializer.Deserialize<List<string>>(jsonResponse);

                if (nodeList != null)
                {
                    Console.WriteLine($@"成功获取到 {nodeList.Count} 个节点：");
                    GlobalModel.ETPublicServer = nodeList;
                    Dispatcher.UIThread.Invoke(GetXboxUser);
                }
                else
                {
                    Console.WriteLine(@"反序列化结果为空。");
                    Dispatcher.UIThread.Invoke(() => MainPage.Instance.SelTag.SelectedIndex = 0);
                }

                Dispatcher.UIThread.Invoke(DialogHost.Close);
            }
            catch
            {
                Dispatcher.UIThread.Invoke(DialogHost.Close);
                Dispatcher.UIThread.Invoke(() => MainPage.Instance.SelTag.SelectedIndex = 0);
            }
        });
    }

    private void GetXboxUser()
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["UI.Page.Multiplayer.FetchingXboxStatus"],
            Content = I18nManager.Instance["UI.Page.Multiplayer.FetchingXboxStatus.Message"]
        });
        Task.Run(async () =>
        {
            var checker = new XboxLoginStatusChecker();
            var status = await checker.GetDetailedXboxStatus();

            if (!status.IsLoggedIn)
            {
                Dispatcher.UIThread.Invoke(DialogHost.Close);
                Dispatcher.UIThread.Invoke(() =>
                {
                    DialogHost.Show(new DialogInfo
                    {
                        Title = I18nManager.Instance["UI.Page.Multiplayer.XboxService"],
                        Content = I18nManager.Instance["UI.Page.Multiplayer.XboxNotLoggedIn"],
                        CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
                    });
                });
                Dispatcher.UIThread.Invoke(() => MainPage.Instance.SelTag.SelectedIndex = 0);
            }
            else if (status.XboxUserInfo == null || string.IsNullOrEmpty(status.XboxUserInfo.Gamertag))
            {
                Dispatcher.UIThread.Invoke(DialogHost.Close);
                Dispatcher.UIThread.Invoke(() =>
                {
                    DialogHost.Show(new DialogInfo
                    {
                        Title = I18nManager.Instance["UI.Page.Multiplayer.XboxService"],
                        Content = I18nManager.Instance["UI.Page.Multiplayer.XboxStatusUnavailable"],
                        CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
                    });
                });
                Dispatcher.UIThread.Invoke(() => MainPage.Instance.SelTag.SelectedIndex = 0);
            }
            else
            {
                GlobalModel.XboxUserInfo = status.XboxUserInfo;
                Dispatcher.UIThread.Invoke(DialogHost.Close);
            }
        });
    }
}