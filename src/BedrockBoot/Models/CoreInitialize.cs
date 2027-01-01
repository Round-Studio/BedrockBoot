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
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Manifest;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Account.Microsoft;
#if OSX
using BedrockBoot.MacOS.Models.Runtime;
#endif
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Helper.GravityCone;
using BedrockBoot.Models.Pack.DllMods;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Models.Pack.Game.Options;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Helper;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Standard.Interface.Platform;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Views.Control.Widgets.DesktopWidgets;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.TaskItem;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Plugin.BedrockBoot.Register;
#if WINDOWS
using BedrockBoot.Windows;
using BedrockBoot.Windows.Models.Helper;
using BedrockBoot.Windows.Models.Helper.Gdk;
using BedrockBoot.Windows.Models.Helper.Uwp;
#endif
#if LINUX
using BedrockBoot.Linux;
using BedrockBoot.Proton;
using BedrockBoot.Views.DialogContent.Linux;
#endif
#if OSX
using BedrockBoot.MacOS;
#endif

namespace BedrockBoot.Models;

public class CoreInitialize
{
    private static I18nManager I18n => I18nManager.Instance;

    public static async Task Init()
    {
        InitLaunchServices();
        // 协议门放在最前：未同意前不做任何注册与初始化，
        // 同意（弹窗或初次使用向导的协议页）之后由重新进入的 Init 补跑，
        // 这样桌面小组件注册也不会被跑两遍
        CheckUserAgreement();
        if (!Core.Global.GlobalModel.Config.Data.IsAgreeTerms) return;

        DesktopWorkspace.WidgetRegister(new()
        {
            Name = I18nManager.Instance["Widget.Clock.Name"],
            Description = I18nManager.Instance["Widget.Clock.Desc"],
            Type = WidgetType.Timer,
            WidgetTypeof = typeof(WidgetTimer),
            DefaultSize = WidgetSize.Small
        });
        DesktopWorkspace.WidgetRegister(new()
        {
            Name = I18nManager.Instance["Widget.RecentPlay.Name"],
            Description = I18nManager.Instance["Widget.RecentPlay.Desc"],
            Type = WidgetType.LeastPlay,
            WidgetTypeof = typeof(WidgetLaunchGame),
            DefaultSize = WidgetSize.Large
        });

        // 加载功能配置文件
        try
        {
            GlobalModel.FunctionOption = await new JsonResourceEntity()
                .LoadJsonResourceAsync<FunctionOptionEntry>(
                    "avares://BedrockBoot/Manifest/Function/FunctionOption.json");
            GlobalModel.CustomManifest = await new JsonResourceEntity()
                .LoadJsonResourceAsync<CustomManifest>(
                    "avares://BedrockBoot/Manifest/DefaultCustomManifest.json");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Failed to load FunctionOption: {ex}");
        }

        // 核心引擎异步初始化
        _ = InitBedrockCoreAsync();
#if WINDOWS
        // GDK 实例的原生崩溃捕获（PreLoad.NET 进程内报告），仅 Windows 有该流程
        GameCrashReportWatcher.CrashReportGenerated += args =>
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                if (args.Report == null)
                {
                    return;
                }

                try
                {
                    GlobalModel.MainWindow.OpenDraw(new DrawGameCrashContent(args), I18nManager.Instance["CrashReport.Drawer.Title"], "\uE81F");
                }
                catch (Exception ex)
                {
                    // 追踪界面打不开时至少要让用户知道游戏异常退出了
                    Console.WriteLine($@"游戏错误追踪器打开失败：{ex}");
                    GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
                    {
                        Title = I18nManager.Instance["CrashReport.GameExited.Title"],
                        Message = string.Format(I18nManager.Instance["CrashReport.Drawer.OpenFailed"], args.ExitCode, ex.Message)
                    });
                }
            });
        };
#endif

#if WINDOWS
        // 注册文件关联
        HandleFileAssociations();
        if (Core.Global.GlobalModel.Config.Data.IsCheckAppSdkAtStartup)
            _ = GetSdkInstalledMode(isStartup: true);
#endif
        Task.Run(() =>
        {
            _ = GetDevelopMode();
            _ = PreLoadDependencyHelper.CheckAndUpdateAsync();
        });

        RegisterService.API.LaunchingEvent.Add(path =>
        {
            File.WriteAllText(Path.Combine(path, "config", "BedrockBoot2", ".bb.version"), GlobalModel.BodyVersion);

            File.WriteAllText(Path.Combine(path, "config", ".launcher.info"),
                Process.GetCurrentProcess().MainModule!.FileName);
            var config = GameInfoHelper.GetVersionConfig(path);
            GamePortHelper.AddInstance(config);
            Console.WriteLine(@"开始同步游戏配置文件");
            Console.WriteLine($@"当前实例配置：{config.Config.IsSyncPublicOptions}");
            if (config.Config.IsSyncPublicOptions)
            {
                if (Core.Global.GlobalModel.Config.Data.PublicOptionsConfig == null) return;
                if (Core.Global.GlobalModel.Config.Data.PublicOptionsConfig.PubOptionsInstancePath != null &&
                    Core.Global.GlobalModel.Config.Data.PublicOptionsConfig.PubUser != null)
                {
                    var sourceManager =
                        new GameOptionsManager(GameInfoHelper.GetVersionConfig(Core.Global.GlobalModel.Config.Data
                            .PublicOptionsConfig.PubOptionsInstancePath));

                    var aimManager = new GameOptionsManager(GameInfoHelper.GetVersionConfig(path));
                    aimManager.GetUsers().ForEach(user =>
                    {
                        aimManager.SaveGameOptions(
                            sourceManager.GetGameOptions(
                                Core.Global.GlobalModel.Config.Data.PublicOptionsConfig.PubUser), user);
                    });
                }
            }
        });

        RegisterService.API.LaunchingEvent.Add(path =>
        {
            var conf = GameInfoHelper.GetVersionConfig(path);

            conf.Config.IsNativeException = true;
            GameInfoHelper.SaveVersionConfig(conf);
        });

        // 多账户模式下启动器打开就刷新默认账户的凭证，与"启动前选择账户"开关无关；
        // 上次刷新在阈值内时任务项自己会跳过网络请求
        if (Core.Global.GlobalModel.Config.Data.IsUseMultipleUsers)
            _ = RefreshDefaultAccountOnStartup();

        RegisterService.API.LaunchingEvent.Add(path =>
        {
            var conf = GameInfoHelper.GetVersionConfig(path);
            if (!conf.Config.IsModes) return;
            LoadersManager.AllLoaders.ForEach(entry =>
            {
                var instance = entry.Create();
                instance.InitLoader(conf);
                try
                {
                    instance.PreLaunch();
                    Console.WriteLine($@"模组加载器 {instance.LoaderName} 准备完毕");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"准备模组加载器 {instance.LoaderName} 时出现错误：{ex}");
                }
            });
        });

#if LINUX
        ProtonCore.InitializeEnvironment();
        
        var lst = ProtonCore.GetInstalledVersions();
        if (!ProtonNeoCore.IsInstalledKits())
        {
            DialogHost.Show(new DialogInfo()
            {
                Content = I18nManager.Instance["Task.Launch.Proton.Content"],
                Title = I18nManager.Instance["Task.Launch.Proton.Title"],
                CloseButtonText = I18nManager.Instance["Task.Launch.Proton.Download"],
                PrimaryButtonText = I18nManager.Instance["Task.Launch.Proton.Exit"],
                AccountButton = DialogButtons.CloseButton,
                PrimaryAction = () =>
                {
                    Console.WriteLine("用户不同意下载 ProtonGDK，正在退出启动器...");
                    Environment.Exit(0);
                },
                CloseAction = () =>
                {
                    var dialog = new DialogDownloadProtonGDKContent();
                    DialogHost.Show(new DialogInfo()
                    {
                        Content = dialog,
                        Title = I18nManager.Instance["Task.Launch.Proton.DownloadComponent"]
                    });
                    dialog.Download();
                }
            });
        }
#endif

#if OSX
        var macEnvStatus = BedrockBoot.MacOS.Models.Runtime.MacOSWineInstaller.CheckStatus();
        if (!macEnvStatus.IsReady)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                DialogHost.Show(new DialogInfo()
                {
                    Title = "配置 macOS Wine 运行环境",
                    Content = "未检测到完整的 macOS Wine / DXVK / GDK 运行环境。是否立即一键下载并自动配置？（约需 2~3 GB 磁盘空间）",
                    CloseButtonText = "一键配置",
                    PrimaryButtonText = "稍后再说",
                    AccountButton = DialogButtons.CloseButton,
                    CloseAction = () =>
                    {
                        var dialog = new BedrockBoot.Views.DialogContent.MacOS.DialogSetupMacOSEnvContent();
                        DialogHost.Show(new DialogInfo()
                        {
                            Content = dialog,
                            Title = "一键配置 macOS Wine 环境"
                        });
                        dialog.StartSetup();
                    }
                });
            });
        }
#endif
    }

    internal static void InitLaunchServices()
    {
        // 主窗口和 -jump 都需要数据目录解析，不能只在完整 UI 初始化中接线。
        IsolationCoreHelper.GetRealFolderFunc = IsolationCore.GetRealPath;
    }

    /// <summary>装配平台框架：启动服务 + 账户回调接线 + PlatformCore.InstallAsync + 解码/启动开关。
    /// -jump 快捷启动等无主窗口场景可在启动游戏前单独调用。</summary>
    public static async Task InitPlatformAsync()
    {
        InitLaunchServices();
        try
        {
            PlatformCore.GetMsAccountConfig = () =>
            {
                var accounts = MsAccountManager.Accounts;
                if (accounts?.Accounts is not { Count: > 0 })
                    throw new LaunchFailure("NO_ACCOUNT", "CoreInit.NoAccount.Content");

                if (Core.Global.GlobalModel.Config.Data.IsChooseAccountBeforeLaunch)
                {
                    if (GlobalModel.MainWindow == null)
                        throw new LaunchFailure("ACCOUNT_SELECTION_REQUIRED", "Launch.Failure.SelectAccount");
                    var chosen = GlobalModel.MainWindow.ChooseAccount().GetAwaiter().GetResult();
                    if (chosen == null)
                        throw new OperationCanceledException("已取消选择启动账号。", new CancellationToken(true));
#if OSX
                    XodusServiceManager.SetActiveProfileByBuid(chosen.BUID, chosen.UserName);
#endif
                    return chosen;
                }

                var selected = accounts.Accounts.Find(x => x.BUID == accounts.SelectUserBUID)
                    ?? throw new LaunchFailure("ACCOUNT_NOT_FOUND", "Launch.Failure.Account");
#if OSX
                XodusServiceManager.SetActiveProfileByBuid(selected.BUID, selected.UserName);
#endif
                return selected;
            };
            PlatformCore.OnRefreshAccount = async account =>
            {
                if (account == null)
                {
                    account =
                        MsAccountManager.Accounts.Accounts.Find(x =>
                            x.BUID == MsAccountManager.Accounts.SelectUserBUID);
                }

                if (account == null) return null;

                // 启动前的刷新走任务项：任务列表可见、失败交给启动界面统一提示
                Console.WriteLine(@"正在刷新账户凭证...");
                var refreshed = await TaskRefreshAccountItem.StartRefreshAndWait(account, forLaunch: true);
                Console.WriteLine(@"刷新完毕。");

                return refreshed;
            };

            
#if WINDOWS
            var coreInitUnit = new WindowsCoreInit();
            var launcherType = typeof(BedrockBoot.Windows.Models.Game.EasyLauncher);
            var downloaderType = typeof(BedrockBoot.Windows.Models.Game.EasyDownload);
            var noticeType = typeof(BedrockBoot.Windows.Models.Helper.Notice.NoticeHelper);
            var openFolderType = typeof(BedrockBoot.Windows.Models.Helper.OpenFolderHelper);
            var jumpListType = typeof(BedrockBoot.Windows.Models.JumpListManager);
            var trayType = typeof(BedrockBoot.Windows.Models.Helper.Tray.TrayHelper);
            var mouseLockerType = typeof(BedrockBoot.Windows.Models.Helper.ProcessMouseLocker);
            Func<BuildInfo, Task<List<GameDownloadUrlInfo>>> packageUrlsProvider =
                BedrockBoot.Windows.Models.Game.EasyDownload.GetPackageUrls;
#elif LINUX
            var coreInitUnit =  new LinuxCoreInit();
            var launcherType = typeof(BedrockBoot.Linux.Models.Game.EasyLauncher);
            var downloaderType = typeof(BedrockBoot.Linux.Models.Game.EasyDownload);
            var noticeType = typeof(BedrockBoot.Linux.Models.Helper.Notice.NoticeHelper);
            var openFolderType = typeof(BedrockBoot.Linux.Models.Helper.OpenFolderHelper);
            var jumpListType = typeof(BedrockBoot.Linux.Models.JumpListManager);
            var trayType = typeof(BedrockBoot.Linux.Models.Helper.Tray.TrayHelper);
            var mouseLockerType = typeof(BedrockBoot.Linux.Models.Helper.ProcessMouseLocker);
            Func<BuildInfo, Task<List<GameDownloadUrlInfo>>> packageUrlsProvider =
                BedrockBoot.Linux.Models.Game.EasyDownload.GetPackageUrls;
#elif OSX
            var coreInitUnit = new MacOSCoreInit();
            var launcherType = typeof(BedrockBoot.MacOS.Models.Game.EasyLauncher);
            var downloaderType = typeof(BedrockBoot.MacOS.Models.Game.EasyDownload);
            var noticeType = typeof(BedrockBoot.MacOS.Models.Helper.Notice.NoticeHelper);
            var openFolderType = typeof(BedrockBoot.MacOS.Models.Helper.OpenFolderHelper);
            var jumpListType = typeof(BedrockBoot.MacOS.Models.JumpListManager);
            var trayType = typeof(BedrockBoot.MacOS.Models.Helper.Tray.TrayHelper);
            var mouseLockerType = typeof(BedrockBoot.MacOS.Models.Helper.ProcessMouseLocker);
            Func<BuildInfo, Task<List<GameDownloadUrlInfo>>> packageUrlsProvider =
                BedrockBoot.MacOS.Models.Game.EasyDownload.GetPackageUrls;
#endif
            await PlatformCore.InstallAsync(new PlatformInitFrame()
            {
                CoreInit = coreInitUnit,
                LauncherType = launcherType,
                DownloaderType = downloaderType,
                NoticeServiceType = noticeType,
                OpenFolderServiceType = openFolderType,
                JumpListServiceType = jumpListType,
                TrayServiceType = trayType,
                MouseLockerType = mouseLockerType,
                PackageUrlsProvider = packageUrlsProvider
            });
            PlatformCore.CoreInit?.UpdateUseHardwareDecode(Core.Global.GlobalModel.Config.Data.IsUseHardwareDecode);
            PlatformCore.CoreInit?.UpdateUseNeoLaunch(Core.Global.GlobalModel.Config.Data.IsUseNeoLaunch);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"BedrockCore Init Error: {ex}");

            if (ex.Message.Contains("Not Support Windows Version"))
                await Dispatcher.UIThread.InvokeAsync(() => DialogHost.Show(new DialogInfo
                {
                    Title = I18n["MainWindow.Dialog.UnsupportedSys.Title"],
                    Content = I18n["MainWindow.Dialog.UnsupportedSys.Content"],
                    CloseButtonText = I18n["MainWindow.Dialog.UnsupportedSys.Close"],
                    CloseAction = () => Environment.Exit(1)
                }));
        }
    }

    /// <summary>
    ///     启动器启动时后台刷新默认账户凭证（多账户模式）。走任务项展示进度，
    ///     刷新失败由任务项自己弹 DialogHost 提示，不阻塞主窗口继续初始化。
    /// </summary>
    private static async Task RefreshDefaultAccountOnStartup()
    {
        try
        {
            var accounts = MsAccountManager.Accounts;
            var account = accounts?.Accounts.Find(x => x.BUID == accounts?.SelectUserBUID);
            if (account?.AuthResult == null) return;

            await TaskRefreshAccountItem.StartRefreshAndWait(account);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"启动时刷新账户凭证失败：{ex}");
        }
    }

    /// <summary>主窗口路径的完整核心初始化：平台装配 + 托盘图标。</summary>
    private static async Task InitBedrockCoreAsync()
    {
        await InitPlatformAsync();

        // 托盘右键菜单：打开主窗口 + 退出
        var tray = PlatformCore.Tray;
        if (tray != null)
        {
            tray.SetMenuItems(new List<TrayMenuItem>
            {
                new()
                {
                    Text = I18n["Tray.Menu.OpenMainWindow"],
                    OnClick = () => Dispatcher.UIThread.Post(ShowMainWindow)
                },
                new() { IsSeparator = true },
                new()
                {
                    Text = I18n["Tray.Menu.OfficialWebsite"],
                    OnClick = () => PlatformCore.OpenFolder.Open("https://bb.roundstudio.top/")
                },
                new()
                {
                    Text = I18n["Tray.Menu.Repository"],
                    OnClick = () => PlatformCore.OpenFolder.Open("https://github.com/Round-Studio/BedrockBoot")
                },
                new()
                {
                    Text = I18n["Tray.Menu.BugReport"],
                    OnClick = () => PlatformCore.OpenFolder.Open("https://github.com/Round-Studio/BedrockBoot/issues")
                },
                new() { IsSeparator = true },
                new()
                {
                    Text = I18n["Tray.Menu.Exit"],
                    OnClick = () => Dispatcher.UIThread.Post(() => Environment.Exit(0))
                }
            });
        }

        tray?.Initialize();
#if OSX
        StartShowLauncherSignalWatcher();
#endif
    }

#if OSX
    private static int _showLauncherWatcherStarted;

    /// <summary>监听 Minecraft 菜单栏「显示 BedrockBoot」写入的信号文件，从托盘/最小化恢复主窗口。</summary>
    private static void StartShowLauncherSignalWatcher()
    {
        if (Interlocked.Exchange(ref _showLauncherWatcherStarted, 1) == 1)
            return;

        var signalFile = Path.Combine(BedrockBoot.MacOS.Models.Runtime.MacrockPaths.RootDir, ".show-launcher");
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    if (File.Exists(signalFile))
                    {
                        try { File.Delete(signalFile); }
                        catch { /* ignore */ }
                        Dispatcher.UIThread.Post(ShowMainWindow);
                    }
                }
                catch { /* ignore */ }
                await Task.Delay(400);
            }
        });
    }
#endif

    /// <summary>从托盘或重复启动请求恢复并激活主窗口。</summary>
    internal static void ShowMainWindow()
    {
        var window = GlobalModel.MainWindow;
        if (window == null) return;

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
    }

    private static void CheckUserAgreement()
    {
        if (Core.Global.GlobalModel.Config.Data.IsAgreeTerms) return;

        // 初次使用向导已把用户协议做成独立步骤（语言选择之后），
        // 同意后由向导页回灌配置并重新调用 Init，这里不再弹协议对话框
        if (Core.Global.GlobalModel.Config.Data.IsFirstRun) return;

        DialogHost.Show(new DialogInfo
        {
            Content = new DialogAgreementContent(),
            Title = I18n["MainWindow.Dialog.Agreement.Title"],
            CloseButtonText = I18n["MainWindow.Dialog.Agreement.Agree"],
            CloseAction = () =>
            {
                Core.Global.GlobalModel.Config.Data.IsAgreeTerms = true;
                Core.Global.GlobalModel.Config.Save();

                _ = Init();
            },
            PrimaryButtonText = I18n["MainWindow.Dialog.Agreement.Decline"],
            PrimaryAction = () => Environment.Exit(0),
            AccountButton = DialogButtons.CloseButton
        });
    }

    private static void HandleFileAssociations()
    {
#if RELEASE
        if (GlobalModel.FunctionOption?.IsEnableMcPackOpenWithBody == true)
            OpenAgreement.RegisterAssociation();
#else
        OpenAgreement.RegisterAssociation();
#endif
    }

    private static async Task GetDevelopMode()
    {
#if WINDOWS
        if (!BedrockBoot.Core.Global.GlobalModel.Config.Data.IsCheckDeveloperModeAtStartup)
            return;

        var devModeCheck = DeveloperModeHelper.IsDeveloperModeViaPowerShell();
        if (devModeCheck.Status == DeveloperModeHelper.DeveloperModeCheckStatus.Disabled)
            await DeveloperModeHelper.ShowNotice();
        else if (devModeCheck.Status == DeveloperModeHelper.DeveloperModeCheckStatus.Failed)
            await DeveloperModeHelper.ShowNotice(checkFailed: true);
#endif
    }

    public static async Task GetSdkInstalledMode(bool isStartup = false)
    {
#if WINDOWS
        bool installed;
        try
        {
            installed = await Task.Run(AppSdkChecker.GetInstalled);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Windows App Runtime 1.8 check failed: {ex}");
            if (isStartup) return;

            DialogHost.Show(new()
            {
                Title = I18n["CoreInit.Sdk.CheckFailed.Title"],
                Content = I18n["CoreInit.Sdk.CheckFailed.Content"],
                CloseButtonText = I18n["Shared.Action.Confirm"]
            });
            return;
        }

        if (!installed)
        {
            if (!await AppSdkChecker.ShowNotice()) return;

            DialogHost.Show(new()
            {
                Title = I18n["CoreInit.Sdk.Download"],
                Content = new DialogDownloadAppSdkContent()
            });
        }
        else if (!isStartup)
        {
            DialogHost.Show(new()
            {
                Title = I18n["CoreInit.Sdk.Installed.Title"],
                Content = I18n["CoreInit.Sdk.Installed.Content"],
                CloseButtonText = I18n["Shared.Action.Confirm"]
            });
        }
#endif
    }
}
