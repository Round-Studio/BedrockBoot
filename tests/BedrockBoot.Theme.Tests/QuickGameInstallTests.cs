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

using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Service.Download;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.Pages;
using BedrockBoot.Views.TaskItem;
using BedrockLauncher.Core;
using Round.SDK.Entity;
using Xunit;
using CoreGlobal = BedrockBoot.Core.Global.GlobalModel;
using AppGlobal = BedrockBoot.Models.Global.GlobalModel;

namespace BedrockBoot.Theme.Tests;

public sealed class QuickGameInstallTests
{
    private static BuildInfo Build(string id, MinecraftGameTypeVersion type = MinecraftGameTypeVersion.Release,
        Architecture arch = Architecture.X64) => new()
    {
        Key = id, ID = id, Type = type, BuildType = MinecraftBuildTypeVersion.GDK,
        Variations = [new() { Arch = arch, MetaData = ["test"] }]
    };

    [Fact]
    public void ChoosesLatestCompatibleReleaseByVersionRatherThanTextOrListOrder()
    {
        var latest = Build("1.26.100");
        Assert.Same(latest, QuickGameInstall.LatestRelease([
            Build("1.27.0", MinecraftGameTypeVersion.Preview), Build("1.26.99"),
            Build("1.27.1", arch: Architecture.Arm64), Build("1.30.0", MinecraftGameTypeVersion.Beta),
            Build("invalid"), latest, Build("1.25.999")
        ]));
        Assert.Throws<InvalidDataException>(() => QuickGameInstall.LatestRelease([Build("1.27.0", MinecraftGameTypeVersion.Preview)]));
    }

    private static GameDownloadUrlInfo Source(string name) => new() { Host = name, Url = $"https://{name}.invalid/file" };

    [Fact]
    public async Task RanksPayloadSpeedThenLatencyAndSkipsFailedOrSlowSources()
    {
        var probes = 0;
        var result = await QuickGameInstall.FastestAsync([
            Source("first"), Source("offline"), Source("timeout"), Source("highlatency"), Source("fast"), Source("fast")
        ], async (url, ct) =>
        {
            Interlocked.Increment(ref probes);
            if (url.Contains("offline")) throw new HttpRequestException();
            if (url.Contains("timeout")) await Task.Delay(Timeout.Infinite, ct);
            if (url.Contains("first")) return (1024, TimeSpan.FromSeconds(1), TimeSpan.Zero);
            return (1024, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(url.Contains("fast") ? 10 : 100));
        }, TestContext.Current.CancellationToken, TimeSpan.FromMilliseconds(150));
        Assert.Equal(Source("fast").Url, result);
        Assert.Equal(5, probes);
    }

    [Fact]
    public async Task NeitherFailedNorCancelledProbesSelectASource()
    {
        await Assert.ThrowsAsync<IOException>(() => QuickGameInstall.FastestAsync([Source("empty")],
            (_, _) => Task.FromResult((0, TimeSpan.Zero, TimeSpan.Zero)), TestContext.Current.CancellationToken));
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => QuickGameInstall.FastestAsync([Source("cancel")],
            (_, _) => { stop.Cancel(); return Task.FromResult((1024, TimeSpan.FromSeconds(1), TimeSpan.Zero)); }, stop.Token));
    }

    [AvaloniaFact]
    public async Task LookupIsAlreadyCancellableAndDoesNotStartInstallationAfterCancellation()
    {
        var item = new TaskDownloadGameItem();
        var manager = AppGlobal.TaskManager;
        var pending = new TaskCompletionSource<BuildInfo>();
        var install = item.InstallLatestAsync("unused", ct => pending.Task.WaitAsync(ct));
        Assert.Same(item, Assert.Single(manager.Tasks).Item);
        Assert.True(item.IsIndeterminate);
        Assert.True(item.TryCancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => install);
        Assert.Empty(manager.Tasks);
        Assert.False(item.TryCancel());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyFolderInstallsOnceAndLaunchesTheExactNewInstance(bool switchFolder)
    {
        using var sandbox = new Sandbox();
        var config = CoreGlobal.Config.Data;
        var manager = AppGlobal.TaskManager;
        var release = Build("1.26.6002.0");
        release.Key = "26.60.2";
        var pending = new TaskCompletionSource<BuildInfo>();
        var launches = new List<VersionConfig>();
        var attempts = 0;
        var page = new MainPage(folder =>
        {
            attempts++;
            return new TaskDownloadGameItem().InstallLatestAsync(folder, _ => pending.Task, (build, root, name) =>
                new IntegrationPackTests.FakeDownload(d =>
                {
                    Assert.True(d.RequireNewInstance);
                    Assert.NotNull(d.ResolveDownloadUrlAsync);
                    var path = GamePackageInstaller.GetInstallDirectory(root, name, d.RequireNewInstance);
                    File.WriteAllText(Path.Combine(path, "Minecraft.Windows.exe"), "stub");
                    var data = new VersionConfig { Info = new() { VersionName = name, Version = build.ID, BuildType = build.BuildType } };
                    var dir = Directory.CreateDirectory(Path.Combine(path, "config", "BedrockBoot2"));
                    File.WriteAllText(Path.Combine(dir.FullName, "config.json"), JsonSerializer.Serialize(data));
                }) { InstallFolder = root, GameName = name, BuildInfo = build });
        }, launches.Add);
        var button = page.FindControl<Button>("GameLaunchBtn")!;
        var label = page.FindControl<TextBlock>("EmptyLaunchLabel")!;
        var details = page.FindControl<Grid>("LaunchInstanceContent")!;
        await page.UpdateUIAsync();
        Assert.True(button.IsEnabled);
        Assert.True(label.IsVisible);
        Assert.False(details.IsVisible);
        var launch = page.LaunchSelectedAsync();
        Assert.False(button.IsEnabled);
        await page.LaunchSelectedAsync();
        Assert.Equal(1, attempts);
        Assert.Single(manager.Tasks);
        if (switchFolder)
        {
            config.GameFolderSelIndex = 1;
            await page.UpdateUIAsync();
        }
        pending.SetResult(release);
        await launch;
        Assert.Empty(manager.Tasks);
        var game = Assert.Single(launches);
        Assert.Equal(release.Key, game.Info.VersionName);
        Assert.Equal(release.ID, game.Info.Version);
        Assert.Equal(config.GameFolders[0].GameFolderPath, game.VersionsRootPath);
        Assert.Equal(switchFolder ? 1 : 0, config.GameFolderSelIndex);
        Assert.Equal(0, config.GameFolders[0].GameSelIndex);
        Assert.Equal(switchFolder, label.IsVisible);
        Assert.Equal(!switchFolder, details.IsVisible);
        Assert.True(button.IsEnabled);
    }

    [Fact]
    public void FailedScanDoesNotInviteInstallationAndOnlySuggestsMacPermissionsForDeniedAccess()
    {
        var denied = GameFolderHelper.ScanFailure(new UnauthorizedAccessException());
        var missing = GameFolderHelper.ScanFailure(new DirectoryNotFoundException());
        var other = GameFolderHelper.ScanFailure(new IOException());

        Assert.Null(denied.Games);
        Assert.Null(missing.Games);
        Assert.Null(other.Games);
        Assert.Equal(OperatingSystem.IsMacOS() ? "GameFolder.Scan.MacAccessDenied" : null, denied.ErrorKey);
        Assert.Equal("GameFolder.Scan.Missing", missing.ErrorKey);
        Assert.Null(other.ErrorKey);
    }

    [AvaloniaFact]
    public async Task NoFolderUnreadableFolderConflictAndCancelledInstallNeverLaunch()
    {
        using var sandbox = new Sandbox();
        var config = CoreGlobal.Config.Data;
        var folder = config.GameFolders[0];
        var attempts = 0;
        var launches = 0;
        var page = new MainPage(_ => { attempts++; throw new OperationCanceledException(); }, _ => launches++);
        var button = page.FindControl<Button>("GameLaunchBtn")!;
        await page.UpdateUIAsync();
        await page.LaunchSelectedAsync();
        Assert.True(button.IsEnabled);
        var target = Directory.CreateDirectory(Path.Combine(folder.GameFolderPath, "bedrock_versions", "1.26.60"));
        Assert.Throws<IOException>(() => QuickGameInstall.PrepareTarget(folder.GameFolderPath, Build("1.26.60")));
        Assert.True(target.Exists);
        folder.GameFolderPath = Path.Combine(folder.GameFolderPath, "not-found");
        await page.UpdateUIAsync();
        Assert.False(button.IsEnabled);
        Assert.True(page.FindControl<TextBlock>("UnavailableFolderHint")!.IsVisible);
        Assert.False(page.FindControl<TextBlock>("NoGameTitle")!.IsVisible);
        Assert.False(page.FindControl<TextBlock>("EmptyInstallHint")!.IsVisible);
        await page.LaunchSelectedAsync();
        config.GameFolders.Clear();
        await page.UpdateUIAsync();
        await page.LaunchSelectedAsync();
        Assert.False(button.IsEnabled);
        Assert.Equal(1, attempts);
        Assert.Equal(0, launches);
    }

    private sealed class Sandbox : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("bb-quick-launch-");
        private readonly ConfigEntity<ConfigEntry> _previous = CoreGlobal.Config;

        public Sandbox()
        {
            CoreGlobal.Config = new ConfigEntity<ConfigEntry>(Path.Combine(_root.FullName, "test.json"), false);
            var config = CoreGlobal.Config.Data;
            config.GameFolders = [new() { GameFolderPath = _root.CreateSubdirectory("first").FullName, GameSelIndex = 7 },
                new() { GameFolderPath = _root.CreateSubdirectory("second").FullName }];
            config.GameFolderSelIndex = 0;
        }

        public void Dispose()
        {
            CoreGlobal.Config = _previous;
            _root.Delete(true);
        }
    }
}
