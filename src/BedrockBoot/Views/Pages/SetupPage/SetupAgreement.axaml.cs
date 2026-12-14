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
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace BedrockBoot.Views.Pages.SetupPage;

/// <summary>
///     初次使用向导的用户协议页：勾选"我已阅读并同意"后"下一步"才可点击（按钮常显，只切换启用状态）。
///     同意即写入配置并补跑被协议门拦下的核心初始化；不同意则直接退出启动器。
/// </summary>
public partial class SetupAgreement : UserControl
{
    private bool _isEdit;

    public SetupAgreement()
    {
        InitializeComponent();

        // 之前已同意过（比如向导里回退再前进、或上次同意后没走完向导）时保持勾选，并直接放开下一步
        if (BedrockBoot.Core.Global.GlobalModel.Config.Data.IsAgreeTerms)
        {
            AgreeCheck.IsChecked = true;
            SetupRoot.Instance?.SetNextEnabled();
        }

        _isEdit = true;
    }

    private void AgreeCheck_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!_isEdit)
            return;

        var isAgreed = AgreeCheck.IsChecked == true;
        SetupRoot.Instance?.SetNextEnabled(isAgreed);

        if (!isAgreed || BedrockBoot.Core.Global.GlobalModel.Config.Data.IsAgreeTerms)
            return;

        BedrockBoot.Core.Global.GlobalModel.Config.Data.IsAgreeTerms = true;
        BedrockBoot.Core.Global.GlobalModel.Config.Save();

        // 初次运行时核心初始化被协议门拦下（不再弹对话框），同意后从这里补跑
        _ = BedrockBoot.Models.CoreInitialize.Init();
    }

    private void DeclineBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        Console.WriteLine(@"用户在初次使用向导中不同意用户协议，正在退出启动器...");
        Environment.Exit(0);
    }
}
