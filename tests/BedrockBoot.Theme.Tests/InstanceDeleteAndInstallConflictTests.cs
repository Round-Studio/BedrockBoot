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

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DialogContent.Install;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;
using Xunit;
using CoreGlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Theme.Tests;

public sealed class InstanceDeleteAndInstallConflictTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("bb-delete-conflict-tests-");
    private readonly List<string> _junctions = [];

    private string PathIn(string relative) => Path.Combine(_root.FullName, relative);

    private void CreateJunction(string linkPath, string targetPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        _junctions.Add(linkPath);
    }

    private static void WriteInstanceSkeleton(string instanceDir, string versionName, int dataFileCount = 20)
    {
        Directory.CreateDirectory(Path.Combine(instanceDir, "config", "BedrockBoot2"));
        Directory.CreateDirectory(Path.Combine(instanceDir, "data"));
        File.WriteAllText(Path.Combine(instanceDir, "MicrosoftGame.Config"), "<Game></Game>");
        File.WriteAllBytes(Path.Combine(instanceDir, "Minecraft.Windows.exe"), [0x4D, 0x5A]);
        GameInfoHelper.SaveVersionConfig(new VersionConfig
        {
            VersionPath = instanceDir,
            Info = new VersionConfig.VersionInfo
            {
                Version = "1.26.10",
                VersionName = versionName,
                BuildType = MinecraftBuildTypeVersion.GDK,
                VersionType = MinecraftGameTypeVersion.Release
            }
        });

        for (var i = 0; i < dataFileCount; i++)
            File.WriteAllBytes(Path.Combine(instanceDir, "data", $"asset_{i:D4}.bin"), new byte[64]);
    }

    [Fact]
    public void ConfigEntityReadOnlyDoesNotCreateMissingDirectory()
    {
        var missingDir = PathIn("never-created/config/BedrockBoot2");
        var configPath = Path.Combine(missingDir, "config.json");

        var readOnly = new ConfigEntity<VersionConfig>(configPath, false);
        Assert.NotNull(readOnly.Data);
        Assert.False(Directory.Exists(missingDir));
        Assert.False(File.Exists(configPath));

        var writable = new ConfigEntity<VersionConfig>(configPath, true);
        Assert.NotNull(writable.Data);
        Assert.True(Directory.Exists(missingDir));
        Assert.True(File.Exists(configPath));
    }

    [Fact]
    public async Task DeletingGuardPreventsWatcherAndConcurrentScanFromResurrectingConfig()
    {
        var previous = CoreGlobalModel.Config;
        var gameRoot = PathIn("root");
        var versionsDir = Path.Combine(gameRoot, "bedrock_versions");
        var instanceDir = Path.Combine(versionsDir, "1.26.10");
        var configPath = Path.Combine(instanceDir, "config", "BedrockBoot2", "config.json");
        WriteInstanceSkeleton(instanceDir, "1.26.10", dataFileCount: 200);

        CoreGlobalModel.Config = new ConfigEntity<ConfigEntry>(PathIn("watcher-config.json"), false);
        CoreGlobalModel.Config.Data.GameFolders = [new() { GameFolderName = "Root", GameFolderPath = gameRoot }];

        var watcherFired = 0;
        using var watcher = new FileSystemWatcher(gameRoot, "config.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = true
        };

        void OnChanged(object sender, FileSystemEventArgs e)
        {
            if (GameInfoHelper.IsPathInsideDeletingInstance(e.FullPath))
                return;

            Interlocked.Increment(ref watcherFired);
            _ = GameInfoHelper.GetVersionConfigs(gameRoot);
        }

        watcher.Changed += OnChanged;
        watcher.Created += OnChanged;
        watcher.Deleted += OnChanged;
        watcher.Renamed += OnChanged;
        watcher.EnableRaisingEvents = true;

        var stopProbe = false;
        var probeTask = Task.Run(() =>
        {
            while (!Volatile.Read(ref stopProbe))
            {
                _ = GameInfoHelper.GetVersionConfigs(gameRoot);
                _ = GameInfoHelper.GetVersionConfig(instanceDir);
            }
        });

        try
        {
            using (GameInfoHelper.BeginInstanceDeletion(instanceDir))
            {
                Assert.True(GameInfoHelper.IsDeletingInstance(instanceDir));
                Assert.True(GameInfoHelper.IsPathInsideDeletingInstance(configPath));
                Assert.Null(GameInfoHelper.GetVersionConfig(instanceDir));
                GameInfoHelper.SaveVersionConfig(new VersionConfig { VersionPath = instanceDir });
                // 原有 config.json 未被空配置覆盖
                Assert.Contains("1.26.10", File.ReadAllText(configPath));

                // 模拟删除流程中途先删掉 config.json，确认并发扫描与监听都不会重建它或 config/BedrockBoot2
                File.Delete(configPath);
                await Task.Delay(350);
                Assert.False(File.Exists(configPath));

                InstanceDirectoryCleaner.DeleteDirectory(instanceDir, [20, 40, 80]);
            }

            Assert.False(GameInfoHelper.IsDeletingInstance(instanceDir));
            Assert.False(Path.Exists(instanceDir));
            Assert.Equal(0, Volatile.Read(ref watcherFired));
        }
        finally
        {
            Volatile.Write(ref stopProbe, true);
            await probeTask;
            watcher.EnableRaisingEvents = false;
            CoreGlobalModel.Config = previous!;
        }

        await Task.Delay(350);
        Assert.False(Path.Exists(instanceDir));
    }

    [Fact]
    public void CleanerDeletesReadOnlyFilesLongPathsAndJunctionsWithoutTouchingTargets()
    {
        var instanceDir = PathIn("bedrock_versions/hard-instance");
        var externalTarget = PathIn("external-data");
        var danglingTarget = PathIn("dangling-target");
        Directory.CreateDirectory(instanceDir);
        Directory.CreateDirectory(externalTarget);
        Directory.CreateDirectory(danglingTarget);

        var keepFile = Path.Combine(externalTarget, "keep.txt");
        File.WriteAllText(keepFile, "must-survive");

        var junction = Path.Combine(instanceDir, "linked-mods");
        CreateJunction(junction, externalTarget);

        var danglingTargetRemoved = false;
        string? danglingJunction = null;
        if (OperatingSystem.IsWindows())
        {
            danglingJunction = Path.Combine(instanceDir, "dangling-link");
            CreateJunction(danglingJunction, danglingTarget);
            Directory.Delete(danglingTarget, recursive: true);
            danglingTargetRemoved = true;
        }

        var readOnlyDir = Path.Combine(instanceDir, "ro-dir");
        Directory.CreateDirectory(readOnlyDir);
        var readOnlyFile = Path.Combine(readOnlyDir, "readonly.txt");
        File.WriteAllText(readOnlyFile, "ro");
        File.SetAttributes(readOnlyFile, FileAttributes.ReadOnly);
        File.SetAttributes(readOnlyDir, FileAttributes.ReadOnly);

        var hiddenReadOnly = Path.Combine(instanceDir, "hidden-ro.bin");
        File.WriteAllText(hiddenReadOnly, "hro");
        File.SetAttributes(hiddenReadOnly, FileAttributes.Hidden | FileAttributes.ReadOnly);

        var deepPath = instanceDir;
        for (var i = 0; i < 6; i++)
            deepPath = Path.Combine(deepPath, new string((char)('a' + i), 45));
        Directory.CreateDirectory(deepPath);
        File.WriteAllText(Path.Combine(deepPath, "deep.txt"), "deep");

        InstanceDirectoryCleaner.DeleteDirectory(instanceDir, [10, 20, 50]);

        Assert.False(Path.Exists(instanceDir));
        Assert.True(File.Exists(keepFile));
        if (danglingTargetRemoved)
            Assert.False(Path.Exists(danglingJunction!));
    }

    [Fact]
    public async Task CleanerRetriesDeletePendingFileUntilHandleCloses()
    {
        if (!OperatingSystem.IsWindows()) return;

        var instanceDir = PathIn("bedrock_versions/pending-instance");
        var subDir = Path.Combine(instanceDir, "sub");
        Directory.CreateDirectory(subDir);
        var pendingFile = Path.Combine(subDir, "pending.bin");
        File.WriteAllBytes(pendingFile, [1, 2, 3, 4]);

        // 允许 Delete 共享但暂不关闭句柄，模拟 Windows 杀毒/索引器持有 delete-pending 句柄。
        using var handle = new FileStream(pendingFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var releaseTask = Task.Run(async () =>
        {
            await Task.Delay(120);
            handle.Dispose();
        });

        InstanceDirectoryCleaner.DeleteDirectory(instanceDir, [40, 80, 120, 200]);
        await releaseTask;

        Assert.False(Path.Exists(instanceDir));
    }

    [Fact]
    public void CleanerThrowsInsteadOfSilentlyLeavingFilesWhenExclusivelyLocked()
    {
        var instanceDir = PathIn("bedrock_versions/locked-instance");
        Directory.CreateDirectory(instanceDir);
        var lockedFile = Path.Combine(instanceDir, "locked.bin");
        File.WriteAllBytes(lockedFile, [1, 2, 3]);

        using var exclusive = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => InstanceDirectoryCleaner.DeleteDirectory(instanceDir, [10, 10]));
    }

    [AvaloniaFact]
    public async Task InstallDialogWarnsAndDisablesInstallWhenInstanceDirectoryExists()
    {
        var folderA = PathIn("folderA");
        var folderB = PathIn("folderB");
        Directory.CreateDirectory(Path.Combine(folderA, "bedrock_versions", "1.26.10"));
        Directory.CreateDirectory(Path.Combine(folderA, "bedrock_versions", "leftover"));
        Directory.CreateDirectory(Path.Combine(folderB, "bedrock_versions"));

        var previous = CoreGlobalModel.Config;
        var window = new Window { Width = 840, Height = 600 };
        try
        {
            CoreGlobalModel.Config = new ConfigEntity<ConfigEntry>(PathIn("config.json"), false);
            CoreGlobalModel.Config.Data.GameFolders =
            [
                new() { GameFolderName = "A", GameFolderPath = folderA },
                new() { GameFolderName = "B", GameFolderPath = folderB }
            ];
            CoreGlobalModel.Config.Data.GameFolderSelIndex = 0;

            var page = new DialogGameInstallInfoContent(new BuildInfo
            {
                Key = "1.26.10",
                ID = "1.26.10.0",
                BuildType = MinecraftBuildTypeVersion.GDK,
                Type = MinecraftGameTypeVersion.Release
            });
            var host = new DialogContent(new DialogInfo
            {
                Content = page,
                CloseButtonText = I18nManager.Instance["Dialog.LoaderView.Action.Install"],
                PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"]
            });
            window.Content = host;
            window.Show();
            window.UpdateLayout();

            // 等 UpdateUI 内部触发的 LoadSourcesAsync 在无 CoreGlobal 环境下自然结束，避免清空列表的异步续体与后续断言竞态。
            await Task.Delay(50);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var install = host.FindControl<Button>("CloseBtn")!;
            var errorText = page.FindControl<TextBlock>("TargetErrorText")!;
            var nameBox = page.FindControl<TextBox>("InstallName")!;
            var folderBox = page.FindControl<ComboBox>("InstallFolder")!;

            // 初始默认名 1.26.10 在 folderA 中已存在：显示红色提示并禁用安装按钮。
            Assert.True(errorText.IsVisible);
            Assert.Equal("Dialog.GameInstallInfo.DirectoryExists", errorText.Text);
            var critical = Assert.IsAssignableFrom<ISolidColorBrush>(errorText.Foreground);
            Assert.Equal(((ISolidColorBrush)Application.Current!.Resources["SystemFillColorCriticalBrush"]!).Color,
                critical.Color);
            Assert.False(install.IsEnabled);

            // 即使有可用下载源，目标目录冲突时仍不可安装。
            var source = new GameDownloadUrlInfo { Host = "example.com", Url = "https://example.com/game.zip" };
            await page.PopulateSourcesAsync([source], _ => Task.FromResult(true));
            Assert.True(page.SourcesReady);
            Assert.False(install.IsEnabled);

            // 改用未占用的名称后，提示隐藏且恢复可安装。
            nameBox.Text = "1.26.10-fresh";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(errorText.IsVisible);
            Assert.True(install.IsEnabled);

            // 残留空目录同样触发已存在提示。
            nameBox.Text = "leftover";
            Assert.True(errorText.IsVisible);
            Assert.Equal("Dialog.GameInstallInfo.DirectoryExists", errorText.Text);
            Assert.False(install.IsEnabled);

            // 切换到不含该目录的安装目录后，提示隐藏且恢复可安装。
            folderBox.SelectedIndex = 1;
            Assert.False(errorText.IsVisible);
            Assert.True(install.IsEnabled);

            // 非法名称提示冲突并禁用安装。
            foreach (var invalid in new[] { "   ", "..", "../escape", "CON", "bad." })
            {
                nameBox.Text = invalid;
                Assert.True(errorText.IsVisible);
                Assert.Equal("Integration.Conflict", errorText.Text);
                Assert.False(install.IsEnabled);
            }

            // 切回已存在组合后立即再次拦截。
            page.RestoreDownloadSettings("1.26.10", folderA);
            Assert.True(errorText.IsVisible);
            Assert.Equal("Dialog.GameInstallInfo.DirectoryExists", errorText.Text);
            Assert.False(install.IsEnabled);
        }
        finally
        {
            window.Close();
            CoreGlobalModel.Config = previous!;
        }
    }

    [Theory]
    [InlineData("zh_CN")]
    [InlineData("en_US")]
    [InlineData("zh_TW")]
    [InlineData("yue_HK")]
    [InlineData("ja_JP")]
    [InlineData("ru_RU")]
    public void LocalizationResourcesContainDirectoryExistsAndDeleteFailureKeys(string culture)
    {
        var table = BedrockBoot.Localization.BuiltinStrings.CreateModule().Load(culture);
        Assert.NotNull(table);

        foreach (var key in new[]
                 {
                     "Dialog.GameInstallInfo.DirectoryExists",
                     "Instance.Control.Delete.Failed.Title",
                     "Instance.Control.Delete.Failed.Content"
                 })
        {
            Assert.True(table!.TryGetValue(key, out var value), $"Missing key '{key}' in {culture}");
            Assert.False(string.IsNullOrWhiteSpace(value));
        }
    }

    public void Dispose()
    {
        foreach (var junction in _junctions)
        {
            try
            {
                if (Directory.Exists(junction))
                    Directory.Delete(junction, recursive: false);
            }
            catch
            {
            }
        }

        try
        {
            if (_root.Exists)
                InstanceDirectoryCleaner.DeleteDirectory(_root.FullName, [10, 20, 50]);
        }
        catch
        {
        }
    }
}
