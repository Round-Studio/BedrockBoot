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

using Windows.ApplicationModel;
using Windows.Management.Deployment;
using Windows.System;
using Avalonia.Threading;
using BedrockBoot.Localization;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Windows.Models.Helper.Gdk;

public class AppSdkChecker
{
    // 游戏和工具箱下载的安装器均为 x64。Singleton 可跨版本更新，不能用它的版本判断框架是否已安装。
    private const string FrameworkFamily = "Microsoft.WindowsAppRuntime.1.8_8wekyb3d8bbwe";

    // Minecraft GDK 1.26.71.1 的 MicrosoftGame.Config 和 AppxManifest.xml 声明的 MinVersion。
    public static Version MinimumVersion { get; } = new(8000, 770, 947, 0);

    public static bool MeetsMinimumVersion(PackageVersion version) =>
        new Version(version.Major, version.Minor, version.Build, version.Revision) >= MinimumVersion;

    public static bool GetInstalled()
    {
        var manager = new PackageManager();
        return manager.FindPackagesForUser(string.Empty, FrameworkFamily)
            .Any(package => package.IsFramework &&
                            package.Id.Architecture == ProcessorArchitecture.X64 &&
                            MeetsMinimumVersion(package.Id.Version) &&
                            package.Status.VerifyIsOK());
    }

    public static async Task<bool> ShowNotice()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var dialogInfo = new DialogInfo
            {
                Title = Localizer.Get("CoreInit.Sdk.Missing.Title"),
                Content = Localizer.Get("CoreInit.Sdk.Missing.Content", MinimumVersion),
                CloseButtonText = Localizer.Get("CoreInit.Sdk.Install"),
                PrimaryButtonText = Localizer.Get("CoreInit.Sdk.Ignore"),
                AccountButton = DialogButtons.CloseButton,
                CloseAction = () => tcs.TrySetResult(true),
                PrimaryAction = () => tcs.TrySetResult(false)
            };
            DialogHost.Show(dialogInfo);
        });

        return await tcs.Task;
    }
}
