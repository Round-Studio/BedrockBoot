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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using BedrockBoot.Core;
using BedrockBoot.Localization;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Core.Models;
using BedrockBoot.Models.Global;
using BedrockBoot.Service.Protocol;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Enum.Type;
using PaperConnect.Core.Module.Global;
using Round.SDK.Entity;
using Round.SDK.Enum;
using Round.SDK.Global;
using Round.SDK.Logger;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;
#if WINDOWS
using BedrockBoot.Windows.Models.Helper.Uwp;
using BedrockBoot.Windows.Win32.Windows;
using System.Windows.Forms;
using Application = System.Windows.Forms.Application;
#endif

namespace BedrockBoot;

internal sealed class Program
{
    public static List<string> Args { get; private set; }

#if WINDOWS
    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    private static bool IsStartMemClean = false;
#endif

    [STAThread]
    public static void Main(string[] args)
    {
        RegisterAssemblyResolve();

        Args = args.ToList();

        Models.Global.GlobalModel.IsProgressRunning = true;

        GlobalModel.Config = new ConfigEntity<ConfigEntry>(PathsList.ConfigPath);
        GlobalModel.Config.Load();
        LauncherHttp.Configure(GlobalModel.Config.Data.HttpProxyMode, GlobalModel.Config.Data.HttpProxyAddress);

        // 迁移旧版 0~100 刻度的音量配置到 0~1 刻度
        if (GlobalModel.Config.Data.MediaVolume > 1)
            GlobalModel.Config.Data.MediaVolume /= 100;

        AppUpdater.ProcessStartupArgs(args);

        PluginEnvironment.RunningProduct = ProductEnum.BedrockBoot;
        EnvironmentLabel.ClientId = $"BedrockBoot {Models.Global.GlobalModel.BodyVersion}";

        if (GlobalModel.Config.Data.GatherInfo)
            Task.Run(() =>
                AnalyticsService.PushDeviceLog(Models.Global.GlobalModel.BodyVersion).ContinueWith(_ => { }));

#if WINDOWS
        ApplicationConfiguration.Initialize();
#endif
        if (args.Length > 0 && ArgsAnalytical(args.ToList()))
            return;

#if WINDOWS
        if (GlobalModel.Config.Data.IsConsole)
        {
            AllocConsole();
            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine(@"已开启 Release 中的 Debug 模式，此模式不会生成日志！");
        }
#endif

        var consoleRedirector = new ConsoleRedirector(Path.Combine(PathsList.LogPath,
            $"[BedrockBoot.Logger] {DateTime.Now:yyyy.MM.dd HHmmss.fff}.log"));

        Console.WriteLine(@"日志模块初始化完毕");

        if (BedrockbootUrlProtocol.WakeUp(args))
            return;

        var bedrockBootLogo = $"""
                                 ____           _                 _     ____              _
                                | __ )  ___  __| |_ __ ___   ___ | | __| __ )  ___   ___ | |_
                                |  _ \ / _ \/ _` | '__/ _ \ / _ \| |/ /|  _ \ / _ \ / _ \| __|
                                | |_) |  __/ (_| | | | (_) | (_) |   < | |_) | (_) | (_) | |_
                                |____/ \___|\__,_|_|  \___/ \___/|_|\_\|____/ \___/ \___/ \__|
                               >> BedrockBoot Ver.{Models.Global.GlobalModel.BodyVersion}
                               -----------------------------------------------------------------------
                               """;

        Console.WriteLine(bedrockBootLogo);

        if ((int)GlobalModel.Config.Data.IsolationModel != 0)
            GlobalModel.Config.Data.IsolationModel = IsolationType.Hook;
        _ = Task.Run(() => GlobalModel.Config.Save());

#if WINDOWS
        if (!VCRedistDetector.CheckInInstalledList().IsInstalled)
        {
            var warning = string.Format(
                GetStartupString("Startup.VCRedist.Warning", I18nManager.ResolveLanguage(GlobalModel.Config.Data.Language)),
                "https://docs.roundstudio.top/docs/product/bb/commonQuestion");
            var title = GetStartupString("Startup.VCRedist.Title", I18nManager.ResolveLanguage(GlobalModel.Config.Data.Language));
            var dialog = MessageBox.Show(warning, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);

            if (dialog == DialogResult.OK)
            {
                Application.Run(new DownloadVCWindow());

                return;
            }
        }
#endif

#if WINDOWS
        var primemthrd = new Thread(() =>
        {
            string GetInstanceNameByPid(string processName, int pid)
            {
                var category = new PerformanceCounterCategory("Process");

                string[] instanceNames = category.GetInstanceNames();

                var matchedInstances = instanceNames
                    .Where(name => name.StartsWith(processName, StringComparison.OrdinalIgnoreCase));

                foreach (var instance in matchedInstances)
                    using (var pidCounter = new PerformanceCounter(
                               "Process",
                               "ID Process",
                               instance,
                               true))
                    {
                        try
                        {
                            var instancePid = (int)pidCounter.RawValue;
                            if (instancePid == pid) return instance;
                        }
                        catch (InvalidOperationException)
                        {
                            continue;
                        }
                    }

                return null;
            }

            using (var currentProcess = Process.GetCurrentProcess())
            {
                var processName = currentProcess.ProcessName;
                var pid = currentProcess.Id;


                var instanceName = GetInstanceNameByPid(processName, pid);

                if (string.IsNullOrEmpty(instanceName))
                {
                    Console.WriteLine(@"无法找到当前进程的性能计数器实例。");
                    return;
                }

                Console.WriteLine($@"当前进程实例名: {instanceName} (PID: {pid})");


                using (var memoryCounter = new PerformanceCounter(
                           "Process",
                           "Working Set - Private",
                           instanceName,
                           true))
                {
                    while (true)
                    {
                        try
                        {
                            var value = memoryCounter.RawValue;
                            var mb = value / 1024.0 / 1024.0;
                            if (IsStartMemClean == false && mb >= 95)
                            {
                                IsStartMemClean = true;
                                Windows.Models.ProcessMemoryTrimmer.TrimProcess();
                                Console.WriteLine(@"Memory Cleaned");
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($@"读取内存失败: {ex.Message}");
                        }

                        Thread.Sleep(2000);
                    }
                }
            }
        });
        primemthrd.Name = "PriMemeWorkingSetMonitor";
        // 必须是后台线程：Main 返回后若还有前台线程（本线程 while(true) 永不退出），
        // 进程会一直残留不退出（-jump 快捷启动关窗后卡进程的根因）
        primemthrd.IsBackground = true;
        primemthrd.Start();
#endif
        var appArgs = BedrockbootUrlProtocol.FilterStartupArgs(args).ToArray();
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

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(appArgs);
    }

    /// <summary>
    ///     启动早期取一条文案：沿所选语言的回退链查找，全都缺失时退回键名。
    /// </summary>
    /// <remarks>
    ///     这些提示出现在语言服务启动之前，只能直接读内置语言文件；
    ///     这里不能抛异常，否则"缺一条翻译"会变成"启动即崩"。
    /// </remarks>
    private static string GetStartupString(string key, string culture)
    {
        foreach (var candidate in LocalizationContext.Current.Options.ResolveChain(culture))
        {
            var strings = BuiltinStrings.Load(candidate);
            if (strings is not null && strings.TryGetValue(key, out var value))
                return value;
        }

        LocalizationLog.Warn($"启动提示 {key} 在 {culture} 及其回退链上都没有译文，显示键名");
        return key;
    }

    private static bool ArgsAnalytical(List<string> args)
    {
        foreach (var arg in args)
            switch (arg)
            {
                case "-update":
                    Console.WriteLine(@"触发更新，本次启动将不会拉起窗体。");
                    AppUpdater.StartUpdateFromDownloadedFile(args[args.FindIndex(x => x == "-update") + 1]);
                    return true;

#if WINDOWS
                case "-console":
                    AllocConsole();
                    Console.OutputEncoding = Encoding.UTF8;
                    Console.WriteLine(@"已开启 Release 中的 Debug 模式，此模式不会生成日志！");
                    break;
#endif

                case "-jump":
                    Console.WriteLine(@"快捷启动");
                    args.ForEach(Console.WriteLine);

                    Models.Global.GlobalModel.AppRunType = AppRunType.LaunchGame;

                    return false;

#if WINDOWS
                case "-xuser-host":
                    Console.WriteLine(@"XUser 会话调试启动");
                    args.ForEach(Console.WriteLine);

                    Models.Global.GlobalModel.AppRunType = AppRunType.XUserHost;

                    return false;
#endif

                case "-open":
                    Console.WriteLine(@"导入资源");
                    args.ForEach(Console.WriteLine);

                    // Application.Run(new ImportResourcePack(args.ToList()));
                    Models.Global.GlobalModel.AppRunType = AppRunType.OpenResourcePack;

                    if (Args.Contains("--resource")) Models.Global.GlobalModel.AppRunType = AppRunType.OpenResourcePack;
                    if (Args.Contains("--world")) Models.Global.GlobalModel.AppRunType = AppRunType.OpenWorldPack;
                    if (Args.Contains("--template")) Models.Global.GlobalModel.AppRunType = AppRunType.OpenTemplatePack;

                    return false;
            }

        return false;
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
    }

    private static void RegisterAssemblyResolve()
    {
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, assemblyName) =>
        {
            if (string.IsNullOrEmpty(assemblyName.Name)) return null;

            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == assemblyName.Name);
            if (loaded != null) return loaded;

            var candidatePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"{assemblyName.Name}.dll");
            if (File.Exists(candidatePath))
                try
                {
                    return context.LoadFromAssemblyPath(candidatePath);
                }
                catch
                {
                    // ignored
                }

            return null;
        };

        AppDomain.CurrentDomain.AssemblyResolve += (sender, eventArgs) =>
        {
            var requestedName = new System.Reflection.AssemblyName(eventArgs.Name);
            if (string.IsNullOrEmpty(requestedName.Name)) return null;

            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == requestedName.Name);
            if (loaded != null) return loaded;

            var candidatePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"{requestedName.Name}.dll");
            if (File.Exists(candidatePath))
                try
                {
                    return System.Reflection.Assembly.LoadFrom(candidatePath);
                }
                catch
                {
                    // ignored
                }

            return null;
        };
    }
}