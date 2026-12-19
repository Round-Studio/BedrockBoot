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

#if WINDOWS

using System;
using System.Diagnostics;
using System.IO;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Account.Microsoft;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Windows.Models.Game;
using BedrockBoot.Windows.Models.Xbox;

namespace BedrockBoot.Views.Windows.SystemMethod;

/// <summary>
///     <see cref="LaunchGameWindow"/> 的 XUser 会话调试启动形态（-xuser-host，仅 GDK 实例）。
///     与快捷启动（-jump）共用整条启动管线，游戏由本进程直接启动；这里只放三处差别：
///     强制走 XUser 会话、只认调试用的 PreLoad.NET.dll、补写实例标记文件。
/// </summary>
public partial class LaunchGameWindow
{
    /// <summary>
    ///     在 <see cref="LaunchAsync"/> 里创建启动器之后、调用 LaunchGame 之前执行。
    ///     前置条件不满足一律抛 <see cref="XboxSessionLaunchException"/>：这时还没碰过实例目录，游戏也不会被启动，
    ///     原因留在窗口上。
    /// </summary>
    private void PrepareXUserHost(ILauncher launcher)
    {
        if (launcher is not EasyLauncher easyLauncher)
            throw new XboxSessionLaunchException("当前平台的启动器不支持 XUser 会话启动。");

        // 1. PreLoad.NET.dll 只认环境变量给的那份。启动器下载的组件不一定带 XUser 桥，
        //    用它启动的话游戏起来后没人来取会话，只会在超时后被结束，原因还看不出来。
        string? debugDll = PreLoadDllStore.DebugOverridePath;
        if (debugDll == null)
        {
#if DEBUG
            string? raw = Environment.GetEnvironmentVariable(PreLoadDllStore.DebugDllEnvironmentVariable);
            string detail = string.IsNullOrWhiteSpace(raw) ? "没有设置" : $"指向的文件不存在（{raw.Trim()}）";
            throw new XboxSessionLaunchException(
                $"{PreLoadDllStore.DebugDllEnvironmentVariable} {detail}。-xuser-host 只用该变量指定的 " +
                "PreLoad.NET.dll 启动游戏，不会动启动器下载的组件。");
#else
            // Release 构建不读这个环境变量：调试入口连同它一起关闭
            throw new XboxSessionLaunchException(
                $"{PreLoadDllStore.DebugDllEnvironmentVariable} 只在 Debug 构建中生效，-xuser-host 在 Release 构建里不可用。");
#endif
        }

        // 2. 账户。没有主窗口，弹不出"启动前选择账户"的选择框，直接取启动器当前选中的那个
        MsUserConfig? account = SelectXUserHostAccount();
        if (account == null)
            throw new XboxSessionLaunchException("启动器里没有可用的 Microsoft 账户。");
        PlatformCore.GetMsAccountConfig = SelectXUserHostAccount;

        VersionConfig versionInfo = _versionInfo
                                    ?? throw new XboxSessionLaunchException("没有可启动的实例。");

        // XUser 会话只对 GDK 实例有意义（xgameruntime.dll 是 GDK 的）
        if (versionInfo.Info.BuildType != BedrockLauncher.Core.MinecraftBuildTypeVersion.GDK)
            throw new XboxSessionLaunchException("-xuser-host 只支持 GDK 实例。");

        Console.WriteLine($@"-xuser-host：实例 {versionInfo.VersionPath}");
        Console.WriteLine($@"-xuser-host：PreLoad.NET.dll = {debugDll}");
        if (XboxSessionAuth.IsLocalAccount(account.Xuid))
        {
            // 桥在会话与本机账户相同时不接管，这次启动和普通启动没有区别。先说清楚，免得以为桥没生效
            Console.WriteLine(@"-xuser-host：所选账户与本机 Xbox 账户相同，桥不会接管；要调试桥请换一个账户（或用 -account 指定）");
        }

        easyLauncher.ForceXboxSession = true;

        // 3. 实例标记。主窗口启动时这两份文件由 LaunchingEvent 写入，快捷启动路径不注册那些事件；
        //    而 XboxSessionLauncher 靠 .bb.version 确认实例归启动器管，PreLoad.NET 启动时要读 .launcher.info。
        //    没经过主窗口启动过的实例在这里补上，内容与 LaunchingEvent 写的一致。
        File.WriteAllText(Path.Combine(versionInfo.VersionPath, "config", "BedrockBoot2", ".bb.version"),
            BedrockBoot.Models.Global.GlobalModel.BodyVersion);
        File.WriteAllText(Path.Combine(versionInfo.VersionPath, "config", ".launcher.info"),
            Process.GetCurrentProcess().MainModule!.FileName);
    }

    /// <summary>
    ///     启动器当前选中的账户；命令行带 <c>-account &lt;BUID&gt;</c> 时用它指定的那个。
    /// </summary>
    private static MsUserConfig? SelectXUserHostAccount()
    {
        var root = MsAccountManager.Accounts;
        if (root == null) return null;

        var index = Program.Args.FindIndex(a => a == "-account");
        if (index >= 0 && index + 1 < Program.Args.Count)
        {
            string wanted = Program.Args[index + 1];
            return root.Accounts.Find(x => x.BUID == wanted)
                   ?? throw new XboxSessionLaunchException($"-account 指定的账户不存在：{wanted}");
        }

        return root.Accounts.Find(x => x.BUID == root.SelectUserBUID);
    }
}

#endif
