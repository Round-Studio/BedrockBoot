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

using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Models.Account.Microsoft;
#if OSX
using BedrockBoot.MacOS.Models.Runtime;
#endif
using BedrockBoot.Views.Control.Items.Xbox;
using BedrockBoot.Views.Pages;
using BedrockBoot.Views.Pages.MainSubPage;
using BedrockBoot.Views.Pages.SettingSubPage;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.View;

namespace BedrockBoot.Views.Control.Widgets;

public partial class AccountPanel : UserControl
{
    private bool IsEdit = false;
    public AccountPanel()
    {
        InitializeComponent();
    }

    internal void PrepareAvatars(double scale)
    {
        foreach (var item in AccountList.Items)
            if (item is ItemViewItem { Content: AccountSmallItem row })
                _ = row.PrepareAvatarAsync(scale);
    }

    internal void UpdateAccount()
    {
        IsEdit = false;
        if (Core.Global.GlobalModel.Config.Data.IsUseMultipleUsers)
        {
            var users = MsAccountManager.Accounts?.Accounts ?? [];
            NullCard.IsVisible = users.Count == 0;
            var selIndex = users.FindLastIndex(user => user.BUID == MsAccountManager.Accounts?.SelectUserBUID);

            AccountList.Items.Clear();
            users.ForEach(user =>
            {
                AccountList.Items.Add(new ItemViewItem
                {
                    Width = 208,
                    Content = new AccountSmallItem(user)
                });
            });
            AccountList.SelectedIndex = selIndex;
        }

        IsEdit = true;
    }

    private async void AccountList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEdit)
        {
            var selectedAccount = MsAccountManager.Accounts?.Accounts[AccountList.SelectedIndex];
            MsAccountManager.AccountConfigEntity?.Data.SelectUserBUID = selectedAccount?.BUID;
            MsAccountManager.SaveAccounts();
#if OSX
            XodusServiceManager.SetActiveProfileByBuid(selectedAccount?.BUID, selectedAccount?.UserName);
#endif

            await Models.Global.GlobalModel.MainWindow.UpdateAccount(true);

            // 面板不再随鼠标移开自动收起，选完账户就手动关掉，避免挡着主界面
            Models.Global.GlobalModel.MainWindow.CloseAccountPanel();
        }
    }

    private void GoToAccountPage_OnClick(object? sender, RoutedEventArgs e)
    {
        // 面板在窗口层级，跳转前先收起，否则会盖在新打开的设置页上
        Models.Global.GlobalModel.MainWindow.CloseAccountPanel();

        MainPage.Instance.SelectTagPage("main:setting");
        MainSettingPage.NavigateTo(new SettingAccount());
    }
}