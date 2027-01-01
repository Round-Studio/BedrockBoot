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
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Entity;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Style;
using BedrockBoot.Service.Protocol;
using BedrockBoot.Views.Windows;
using BedrockBoot.Views.Windows.SystemMethod;
using BedrockBoot.WatchDog.Entity;
using BedrockBoot.Models.Pack.Game.Archive;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface.Platform.Game;
using OnePointUI.Avalonia.Style.Core;
using Round.SDK.Entity;
using Application = Avalonia.Application;
using ExceptionWindow = BedrockBoot.Views.Windows.SubWindows.ExceptionWindow;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;
using Window = Avalonia.Controls.Window;

namespace BedrockBoot;

public class App : Application
{
    internal static AccentThemeService AccentTheme { get; private set; } = null!;

    public override void Initialize()
    {
        if (GlobalModel.Config == null)
        {
            GlobalModel.Config = new ConfigEntity<ConfigEntry>(PathsList.ConfigPath);
        }

        ServicePointManager.DefaultConnectionLimit = 1024;

        ThemeManager.Initialize(this);
        AvaloniaXamlLoader.Load(this);
        AccentTheme = new AccentThemeService(this, GlobalModel.Config);
        AccentTheme.Apply();

        // 缺翻译的显示策略必须在第一次建表之前灌进去，否则启动瞬间的表用默认值生成、之后不再重建。
        LanguageService.Current.Options = LanguageService.Current.Options
            .WithMissingKeyStyle(GlobalModel.Config.Data.MissingKeyStyle);

        I18nManager.AddLanguage();
        I18nManager.Instance.SystemLanguage(GlobalModel.Config.Data.Language);

        // 订阅所有全局异常处理器
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        Dispatcher.UIThread.UnhandledException += UIThread_UnhandledException;

        Console.WriteLine(@"异常订阅已完毕");

        var watchDog = new WatchDog.WatchDog(new WatchConfig());
        watchDog.Start();

        // 注册游戏启动与退出时的自动存档备份逻辑
        ILauncher.OnGameLaunched = version =>
        {
            _ = Task.Run(() => ArchiveAutoBackupHelper.AutoBackupModifiedArchivesAsync(version, AutoBackupTriggerTiming.Launch));
        };
        ILauncher.OnGameExited = version =>
        {
            _ = Task.Run(() => ArchiveAutoBackupHelper.AutoBackupModifiedArchivesAsync(version, AutoBackupTriggerTiming.Exit));
        };

        // 必须在 Avalonia UI 线程初始化之后再启动：StorageRefresh 会访问 Dispatcher.UIThread，
        // 若在 Main 中提前于 BuildAvaloniaApp 运行，会把 UIThread 绑定到线程池线程导致启动崩溃。
        var cacheConfig = GlobalModel.Config.Data;
        var cacheAutoCleanupDays = cacheConfig.CacheAutoCleanupDays;
        var categories = cacheConfig.CacheAutoCleanupCategories;
        var gameRoots = cacheConfig.GameFolders.Select(folder => folder.GameFolderPath).ToArray();
        _ = Task.Run(async () =>
        {
            var cleaned = false;
            try
            {
                cleaned = Models.Helper.CacheManagement.ClearExpired(cacheAutoCleanupDays, DateTime.UtcNow, categories, gameRoots);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Could not automatically clean launcher caches: {ex}");
            }
            await Models.Helper.StorageRefresh.InitializeAsync(gameRoots, cleaned);
        });
    }

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception;
        LogException(exception, "AppDomain");
        ShowErrorDialog(exception);

        // 非致命错误可以继续运行
        if (!e.IsTerminating)
        {
        }
    }

    private void TaskScheduler_UnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
    {
        LogException(e.Exception, "Task");
        // ShowErrorDialog(e.Exception);
        e.SetObserved(); // 标记为已处理
    }

    private void ShowErrorDialog(Exception ex)
    {
        if (ex.ToString().Contains("System.Net.Sockets.Socket")) return;
        try
        {
            if (!Directory.Exists(PathsList.ReportPath)) Directory.CreateDirectory(PathsList.ReportPath);
            var errorReportJson = ErrorReport.Create(GlobalModel.Config.Data, "错误报告", ex);
            errorReportJson.SaveToFile(Path.Combine(PathsList.ReportPath,
                DateTime.Now.ToString("yyyyMMddHHmmss") + ".json"));
            Dispatcher.UIThread.Invoke(() => { new ExceptionWindow(errorReportJson).Show(); });
        }
        catch (Exception dialogEx)
        {
            // 如果对话框本身出错，至少记录到控制台
            Console.WriteLine($@"显示错误对话框时出错: {dialogEx}");
        }
    }

    private void LogException(Exception ex, string source)
    {
        Console.WriteLine($@"{source} 异常: {ex?.ToString() ?? "未知异常"}");
    }

    private void UIThread_UnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogException(e.Exception, "UI Thread");
        ShowErrorDialog(e.Exception);
        e.Handled = true; // 阻止应用崩溃
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avalonia 12 removed BindingPlugins.DataValidators; the data annotations
            // validation plugin is disabled by default and no longer needs to be removed.

            Window window = null;

            switch (Models.Global.GlobalModel.AppRunType)
            {
                case AppRunType.Default:
                    window = new MainWindow();
                    break;
                case AppRunType.OpenResourcePack:
                    window = new ImportResourcePack();
                    break;
                case AppRunType.OpenWorldPack:
                    window = new ImportWorldPack();
                    break;
                case AppRunType.OpenTemplatePack:
                    window = new ImportTemplatePack();
                    break;
                case AppRunType.LaunchGame:
                    window = new LaunchGameWindow();
                    break;
            }

            if (window == null) throw new NullReferenceException();

            desktop.MainWindow = window;
            window.Opened += (_, _) => Models.Helper.MacOSAppUpdater.AcknowledgeStartup(
                Program.Args.ToArray(), Environment.ProcessPath ?? string.Empty);

#if OSX
            SetMacOSDockIcon();
#endif

            BedrockbootUrlProtocol.ExecutePendingRequest();
        }

        base.OnFrameworkInitializationCompleted();
    }

#if OSX
    /// <summary>
    /// dotnet run / 裸可执行文件运行时没有 .app Bundle 的 .icns，需要手动把图标喂给 Dock。
    /// </summary>
    private static void SetMacOSDockIcon()
    {
        try
        {
            // Dock 图标需按 Apple 规范四周留白，使用 macOS 专用图标
            using var stream = Avalonia.Platform.AssetLoader.Open(
                new Uri("avares://BedrockBoot/Assets/Icon/macOS/BedrockBoot.Icon.macOS.512.png"));
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            BedrockBoot.MacOS.Models.Helper.MacOSDockIcon.Set(ms.ToArray());
        }
        catch
        {
            // optional icon
        }
    }
#endif

    public static void LoadColor(string colorCode, ThemeModelEnum theme) =>
        AccentTheme.SetThemePack(colorCode, theme);

    private void AboutMenuItem_OnClick(object? sender, EventArgs e)
    {
#if OSX
        Dispatcher.UIThread.Post(() =>
        {
            byte[]? iconBytes = null;
            try
            {
                using var stream = Avalonia.Platform.AssetLoader.Open(
                    new Uri("avares://BedrockBoot/Assets/Icon/macOS/BedrockBoot.Icon.macOS.128.png"));
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                iconBytes = ms.ToArray();
            }
            catch
            {
                // optional icon
            }

            BedrockBoot.MacOS.Models.Helper.MacOSAboutPanel.Show(
                "BedrockBoot",
                Models.Global.GlobalModel.BodyVersion,
                "Minecraft Bedrock Edition 跨平台启动器",
                "Copyright © 2025-2026 Round-Studio",
                iconBytes);
        });
#endif
    }
}