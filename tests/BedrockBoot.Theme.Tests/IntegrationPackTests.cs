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

using System.IO.Compression;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using BedrockBoot.Models.Pack.Game.Integration;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockBoot.Standard.Entity.Game.Pack.Mods;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DialogContent.Install;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Views.TaskItem;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;
using BedrockBoot.Standard.Entity;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;
using SkiaSharp;
using Xunit;
using CoreGlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Theme.Tests;

public sealed class IntegrationPackTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("bb-v2-tests-");
    private readonly Recorder _progress = new();
    private string PathIn(string name) => Path.Combine(_root.FullName, name);
    private string Package => PathIn("test.mcpint");

    private string Put(string name, string text)
    {
        var file = PathIn(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private VersionConfig Instance(string name = "src") => new()
    {
        VersionPath = PathIn(name), Info = new() { Version = "1.26.6002.0", VersionName = name, BuildType = MinecraftBuildTypeVersion.GDK },
        Config = new() { IsVersionIsolated = true, IsolatedConfig = new() { IsolatedType = ConfigType.Instance }, OtherCommand = "private-arg", IsConsole = true }
    };

    private IntegrationExport Export(bool terms = false) => new(new PackInfo
    {
        Name = "雪山", Authors = [new() { Name = "author", Links = ["https://example.com"] }],
        Version = [1, 0, 0, 2], VersionInfo = IntegrationPackager.Describe(Instance().Info), MostAllowLicence = terms
    }, new(), "# Read me", terms ? "Terms of use" : "");

    private IntegrationInstall Request(bool accept = true, bool trust = true) => new(Package, IntegrationArchive.Preview(Package),
        _root.FullName, "installed", accept, trust, "9876");

    private async Task Prepare(IntegrationInstall request, string temp = "stage")
    {
        var contents = new IntegrationContents(PathIn(temp), _progress, CancellationToken.None);
        await contents.PrepareAsync(request, PathIn("installed"));
    }

    [AvaloniaFact]
    public async Task RoundTripStagesOnlySelectedDataAndPreservesModSettings()
    {
        if (!OperatingSystem.IsWindows()) return; // 非 Windows 的公共 Proton 目录不是测试目标。
        const string config = "src/config/BedrockBoot2/";
        const string users = config + "isolation/Users/";
        Put("src/Minecraft.Windows.exe", "game");
        Put(config + "config.json", "private-arg");
        foreach (var (folder, type) in new[] { ("resource_packs", "resources"), ("behavior_packs", "data"), ("skin_packs", "skin_pack") })
            Put(users + "Shared/games/com.mojang/" + folder + "/Test/manifest.json",
                JsonSerializer.Serialize(new { header = new { uuid = Guid.NewGuid() }, modules = new[] { new { type } } }));
        Put(users + "123/games/com.mojang/minecraftWorlds/World/level.dat", "first");
        Put(users + "456/games/com.mojang/minecraftWorlds/World/level.dat", "second");
        Put(config + "capes/Blue/manifest.json", JsonSerializer.Serialize(new { header = new { uuid = Guid.NewGuid() } }));
        Put(config + "capes/Blue/cape.json", "{\"capes\":[]}");
        var a = Put(config + "mods/a.dll", "not executable");
        Put(config + "mods/b.dll", "test");
        Put(config + "mods.json", JsonSerializer.Serialize(new[] { new ModInfo { File = a, IsPreLoad = true, IsEnabled = false, InjectDelay = 300 } }));
        const string ll = config + "levilamina/";
        Put(ll + "preloader/bin/PreLoader.dll", "stub");
        Put(ll + "bedrock_runtime_data", "stub");
        Put(ll + "config.json", "{\"isEnable\":false}");
        Put(ll + "ll.mods/LeviLamina/manifest.json", "{\"name\":\"LeviLamina\",\"version\":\"1.2.3\"}");
        Put(ll + "ll.mods/LeviLamina/LeviLamina.dll", "stub");
        Put(ll + "ll.mods/Example/manifest.json", "{\"name\":\"Example\",\"version\":\"1.1.0\"}");
        Put(ll + "ll.mods/Example/.bb/source.json", "{\"id\":\"github.com/Author/Example\"}");
        Put(ll + "ll.mods/Example/Example.dll", "stub");
        var offline = new IntegrationLeviCatalog
        {
            Index = () => Task.FromException<LeviModsIndexResponse>(new IOException("offline")),
            Detail = _ => Task.FromException<LeviModDetail>(new IOException("offline")),
            LoaderVersions = () => Task.FromException<LeviLaminaVersionDb?>(new IOException("offline"))
        };
        await new IntegrationPackager(Instance(), offline).ExportAsync(Export(true), Package, _progress, TestContext.Current.CancellationToken);
        Assert.True(_progress.Values.SequenceEqual(_progress.Values.Order()));
        var request = Request();
        Assert.True(request.Preview.HasMods && request.Preview.HasWorlds);
        Assert.Equal("1.26.60.02", request.Preview.Info.VersionInfo.VersionStr);
        Assert.Equal(new[] { 1, 26, 60, 2 }, request.Preview.Info.VersionInfo.Version);
        Assert.Equal("Terms of use", request.Preview.Licence);
        Assert.Equal("# Read me", request.Preview.Readme);
        using (var zip = ZipFile.OpenRead(Package))
        {
            Assert.Null(zip.GetEntry("Minecraft.Windows.exe"));
            Assert.NotNull(zip.GetEntry("packs/cape_packs/Blue.mccapes"));
            Assert.Null(zip.GetEntry("mods/mods.json"));
            var settings = IntegrationArchive.Text(zip.GetEntry(IntegrationPackager.SettingsFile)!);
            Assert.DoesNotContain("private-arg", settings);
            Assert.DoesNotContain(_root.Name, settings);
            Assert.DoesNotContain(_root.Name, IntegrationArchive.Text(zip.GetEntry("mods/manifest.json")!));
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => Prepare(request with { TrustMods = false }));
        await Assert.ThrowsAsync<InvalidDataException>(() => Prepare(request with { AcceptLicence = false }));
        await Assert.ThrowsAsync<InvalidDataException>(() => Prepare(request with { User = null }));
        var contents = new IntegrationContents(PathIn("stage"), _progress, TestContext.Current.CancellationToken);
        var installed = Instance("installed");
        installed.Config = new();
        await contents.PrepareAsync(request, installed.VersionPath!);
        await contents.ApplyAsync(installed, installed.VersionPath!, request.User);
        var result = PathIn("installed/config/BedrockBoot2");
        var worlds = Path.Combine(result, "isolation/Users/9876/games/com.mojang/minecraftWorlds");
        Assert.Equal(new[] { "first", "second" }, Directory.GetFiles(worlds, "level.dat", SearchOption.AllDirectories).Select(File.ReadAllText).Order());
        Assert.Equal(3, Directory.GetFiles(Path.Combine(result, "isolation/Users/Shared"), "manifest.json", SearchOption.AllDirectories).Length);
        Assert.True(File.Exists(Path.Combine(result, "capes/Blue/cape.json")));
        Assert.True(installed.Config.IsConsole);
        Assert.Empty(installed.Config.OtherCommand);
        var dlls = JsonSerializer.Deserialize<List<ModInfo>>(File.ReadAllText(Path.Combine(result, "mods.json")))!;
        Assert.Equal(2, dlls.Count);
        var dll = dlls.Single(m => m.File.EndsWith("a.dll"));
        Assert.False(dll.IsEnabled);
        Assert.True(dll.IsPreLoad);
        Assert.Equal(300, dll.InjectDelay);
        Assert.True(File.Exists(dll.File));
        Assert.Equal("stub", File.ReadAllText(Path.Combine(result, "levilamina/ll.mods/Example/Example.dll")));
        Assert.Contains("false", File.ReadAllText(Path.Combine(result, "levilamina/config.json")));
    }

    [Fact]
    public async Task SkipsLeftoverPackShellsInsteadOfFailingTheExport()
    {
        if (!OperatingSystem.IsWindows()) return;
        const string users = "src/config/BedrockBoot2/isolation/Users/";
        Put(users + "123/games/com.mojang/minecraftWorlds/Kept/level.dat", "kept");
        foreach (var shell in new[] { "1cUmmNnupSk=", "7cj2kTFQw3o=" })
            foreach (var sub in new[] { "behavior_packs", "resource_packs" })
                Directory.CreateDirectory(PathIn($"{users}123/games/com.mojang/minecraftWorlds/{shell}/{sub}"));
        Put(users + "123/games/com.mojang/resource_packs/Broken/sound.json", "{}");
        var export = Export() with { User = "123", Include = new() { IsEnableBehaviorPack = false, IsEnableSkinPack = false, IsEnableCapes = false } };
        await new IntegrationPackager(Instance()).ExportAsync(export, Package, _progress, TestContext.Current.CancellationToken);
        using var zip = ZipFile.OpenRead(Package);
        Assert.Equal("worlds/Kept.mcworld", Assert.Single(zip.Entries, e => e.FullName.StartsWith("worlds/")).FullName);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("packs/"));
    }

    [Fact]
    public async Task InheritsInstanceIconAsPngUnlessOverridden()
    {
        var token = TestContext.Current.CancellationToken;
        var instance = Instance();
        var packager = new IntegrationPackager(instance);
        instance.Info.GameIconType = GameIconType.Worktable;
        await packager.ExportAsync(Export(), Package, _progress, token);
        Assert.NotNull(Request().Preview.Icon);

        using var bitmap = new SKBitmap(24, 24);
        bitmap.Erase(SKColors.Red);
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        instance.Info.GameIconType = GameIconType.Customization;
        instance.Info.GameIconPath = PathIn("custom.jpg");
        File.WriteAllBytes(instance.Info.GameIconPath, jpeg.ToArray());
        await packager.ExportAsync(Export(), Package, _progress, token);
        using var inherited = SKBitmap.Decode(Request().Preview.Icon);
        Assert.Equal(24, inherited.Width);
        Assert.True(inherited.GetPixel(0, 0).Red > 240);

        bitmap.Erase(SKColors.Blue);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = PathIn("override.png");
        File.WriteAllBytes(path, png.ToArray());
        await packager.ExportAsync(Export() with { Icon = path }, Package, _progress, token);
        Assert.Equal(png.ToArray(), Request().Preview.Icon);
    }

    [Theory]
    [InlineData("client", "android-arm64", "1.2.3", false)]
    [InlineData("server", "win-x64", "1.2.3", false)]
    [InlineData("client", "win-x64", "1.2.4", false)]
    [InlineData("client", "win-x64", "1.2.3-rc.1", false)]
    [InlineData("client", "win-x64", "v1.2.3.0", true)]
    public void MatchesOnlyRestorableClientVersions(string side, string platform, string version, bool found)
    {
        var detail = new LeviModDetail
        {
            Versions = [new LeviModVersion
            {
                Version = version, ManifestUrl = "https://github.com/Author/Example/blob/v1.2.3/lip.toml",
                Variants = new() { [""] = [new() { Side = side, Platform = platform }] }
            }]
        };
        Assert.Equal(found, IntegrationLeviCatalog.FindRelease(detail, "1.2.3") != null);
    }

    [AvaloniaFact]
    public async Task RemoteLeviFilesAreRestoredBeforeLocalSettingsWithoutBundlingDlls()
    {
        const string config = "src/config/BedrockBoot2/";
        const string root = config + "levilamina/";
        const string mods = root + "ll.mods/";
        const string remote = "github.com/Author/Example";
        var token = TestContext.Current.CancellationToken;
        Put(config + "mods/native.dll", "native");
        Put(root + "preloader/bin/PreLoader.dll", "old loader");
        Put(root + "bedrock_runtime_data", "old data");
        foreach (var name in new[] { "LeviLamina", "Example", "Private" })
        {
            Put(mods + name + "/manifest.json", JsonSerializer.Serialize(new { name, entry = name + ".dll", version = "1.2.3" }));
            Put(mods + name + "/" + name + ".dll", "local binary");
            Put(mods + name + "/bin/other.DLL", "local dependency");
            Put(mods + name + "/settings/local.json", "user settings");
            Put(mods + name + "/settings/Cache/drop.txt", "cached");
            Put(mods + name + "/LOGS/file.txt", "log");
            Put(mods + name + "/temp/test", "tmp");
            Put(mods + name + "/settings/cache-options.json", "keep");
        }
        Put(mods + "Private/.bb/source.json", "{\"id\":\"github.com/Author/Private\"}");
        var indexReads = 0;
        var catalog = new IntegrationLeviCatalog
        {
            Index = () =>
            {
                indexReads++;
                return Task.FromResult(new LeviModsIndexResponse { Mods = [new() { Name = "Example", Id = remote },
                    new() { Name = "Private", Id = "github.com/Author/Private" }] });
            },
            Detail = id => Task.FromResult(new LeviModDetail
            {
                Id = id, Name = "Example", Versions = [new()
                {
                    Version = id == remote ? "1.2.3" : "1.2.4", ManifestUrl = "https://github.com/Author/Example/blob/v1.2.3/tooth.json",
                    Variants = new() { ["client"] = [new() { Side = "client", Platform = "win-x64" }] }
                }]
            }),
            LoaderVersions = () => Task.FromResult<LeviLaminaVersionDb?>(new() { Versions = new() { ["1.26.60.02"] = ["1.2.3"] } }),
            LoaderManifest = LoaderManifestAsync
        };
        await new IntegrationPackager(Instance(), catalog).ExportAsync(Export(), Package, _progress, token);
        Assert.Equal(1, indexReads);
        using var zip = ZipFile.OpenRead(Package);
        var archive = new IntegrationArchive();
        var entries = archive.Index(zip, token);
        var manifest = IntegrationArchive.ParseMods(IntegrationArchive.Text(entries["mods/manifest.json"]));
        Assert.Equal("v1.2.3", manifest.Levi["Author/Example"].Info?.ReleaseTag);
        Assert.Equal(LeviModsSource.LeviLaminaModId, manifest.Levi["LiteLDev/LeviLamina"].Info?.Source);
        Assert.Null(manifest.Levi.Values.Single(m => m.Name == "Private").Info);
        Assert.DoesNotContain(entries.Keys, p => p.Contains("/Cache/") || p.Contains("/LOGS/") || p.Contains("/temp/") || p.Contains("/.bb/"));
        Assert.DoesNotContain(entries.Keys, p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !p.Contains("/Private/") && !p.EndsWith("native.dll"));
        Assert.DoesNotContain(entries.Keys, p => p.EndsWith("bedrock_runtime_data"));
        Assert.Contains("mods/ll.mods/Private/bin/other.DLL", entries.Keys);
        Assert.Contains("mods/dll.mods/native.dll", entries.Keys);

        var temp = Directory.CreateDirectory(PathIn("restore")).FullName;
        var destination = Path.Combine(temp, "payload/config/BedrockBoot2");
        var installer = new IntegrationMods(archive, temp, destination, token, catalog, Download);
        await installer.RestoreAsync(entries, manifest, new PortableSettings(), PathIn("installed"), Export().Info.VersionInfo);
        foreach (var name in new[] { "LeviLamina", "Example", "Private" })
        {
            var dir = Path.Combine(destination, "levilamina/ll.mods", name);
            Assert.Equal(name == "Private" ? "local binary" : "server binary", File.ReadAllText(Path.Combine(dir, name + ".dll")));
            Assert.Equal("user settings", File.ReadAllText(Path.Combine(dir, "settings/local.json")));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(dir, "settings/cache-options.json")));
        }
        Assert.Contains(remote, File.ReadAllText(Path.Combine(destination, "levilamina/ll.mods/Example/.bb/source.json")));
        Assert.True(File.Exists(Path.Combine(destination, "levilamina/ll.mods/Example/resource_packs/Example/manifest.json")));

        Task Download(string url, string file, CancellationToken ct)
        {
            if (url.EndsWith("tooth.json"))
                return File.WriteAllTextAsync(file, """
                    {"variants":[{"label":"client","platform":"win-x64","assets":[{"urls":["https://github.com/Author/Example/releases/download/v1.2.3/test.zip"]}]}]}
                    """, ct);
            using var release = ZipFile.Open(file, ZipArchiveMode.Create);
            void Add(string path, string data)
            {
                using var writer = new StreamWriter(release.CreateEntry(path).Open());
                writer.Write(data);
            }
            if (url.Contains("/PreLoader/")) Add("bin/PreLoader.dll", "pre");
            else if (url.Contains("/bedrock-runtime-data/")) Add("bedrock_runtime_data", "data");
            else
            {
                var name = url.Contains("/LeviLamina/") ? "LeviLamina" : "Example";
                Add(name + "/manifest.json", JsonSerializer.Serialize(new { name, entry = name + ".dll", version = "1.2.3" }));
                if (name == "Example") Add("Example/resource_packs/Example/manifest.json", "{\"header\":{},\"modules\":[]}");
                Add(name + "/" + name + ".dll", "server binary");
                Add(name + "/settings/local.json", "default");
            }
            return Task.CompletedTask;
        }
    }

    private static Task<ToothJson?> LoaderManifestAsync(string version) => Task.FromResult<ToothJson?>(new ToothJson
    {
        Version = version, Variants = [new ToothVariant { Side = "client", Platform = "win-x64", Dependencies = new()
        {
            ["github.com/LiteLDev/PreLoader"] = "1.0.0", ["github.com/LiteLDev/bedrock-runtime-data"] = "1.0.0"
        } }]
    });

    [AvaloniaFact]
    public async Task GameAndFourModDownloadsOverlapOnOneDynamicCard()
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        linked.CancelAfter(TimeSpan.FromSeconds(10));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gameStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var manifest = new PackMods();
        for (var i = 0; i < 6; i++)
        {
            var name = $"Test{i}.dll";
            manifest.Dll.Add(name, new PackModInfo { File = name, Type = "preload",
                Info = new PackModSource { Source = "github.com/Author/Test", ReleaseTag = "v1.0.0" } });
        }
        var config = Directory.CreateDirectory(PathIn("payload/config/BedrockBoot2")).FullName;
        var mods = new IntegrationMods(new IntegrationArchive(), _root.FullName, config, linked.Token,
            downloadFile: async (_, file, token) =>
            {
                await gameStarted.Task.WaitAsync(token);
                if (Interlocked.Increment(ref started) == 4) ready.TrySetResult();
                await finish.Task.WaitAsync(token);
                await File.WriteAllTextAsync(file, "stub", token);
            });
        var run = IntegrationInstaller.InstallParallelAsync(async (progress, ct) =>
        {
            gameStarted.SetResult();
            progress.Report(new IntegrationProgress(30, "game"));
            await finish.Task.WaitAsync(ct);
            return Instance();
        }, progress => mods.RestoreAsync(new(), manifest, new(), PathIn("instance"), Export().Info.VersionInfo, progress),
            _progress, linked);
        try
        {
            await ready.Task.WaitAsync(linked.Token);
            Assert.Equal(4, started);
            Assert.False(run.IsCompleted);
            var manager = Models.Global.GlobalModel.TaskManager;
            var card = Assert.IsType<TaskInstallLeviModItem>(Assert.Single(manager.Tasks).Item);
            var list = card.FindControl<StackPanel>("ModProgressList")!;
            Assert.Equal(6, list.Children.Count);
            Assert.All(list.Children, row => Assert.IsType<DownloadBar>(Assert.IsType<StackPanel>(row).Children[1]));
            finish.SetResult();
            await run;
            Assert.Equal(6, started);
            Assert.True(card.IsCompleted);
            Assert.Equal(100, card.Progress);
            Assert.Empty(manager.Tasks);
            Assert.True(_progress.Values.SequenceEqual(_progress.Values.Order()));
            Assert.Equal(84, _progress.Values.Last());
        }
        finally { linked.Cancel(); }
    }

    [AvaloniaFact]
    public async Task DependencyAddsRowNotAnotherTaskAndCardCanCancelBatch()
    {
        using var cts = new CancellationTokenSource();
        var manager = Models.Global.GlobalModel.TaskManager;
        await using (var tasks = new IntegrationModTasks(cts, _progress))
        {
            await tasks.RegisterAsync(["One", "Two"]);
            var card = Assert.IsType<TaskInstallLeviModItem>(Assert.Single(manager.Tasks).Item);
            await tasks.RegisterAsync(["Two", "Dependency"]);
            Assert.Same(card, Assert.Single(manager.Tasks).Item);
            var list = card.FindControl<StackPanel>("ModProgressList")!;
            Assert.Equal(3, list.Children.Count);
            tasks.Report("Two", 45, "Shared.Action.Download");
            tasks.Report("Two", 15, "Task.LeviLamina.Step.Manifest");
            Assert.Equal(15, card.Progress);
            Assert.True(card.TryCancel());
            Assert.True(cts.IsCancellationRequested);
        }
        Assert.Empty(manager.Tasks);
    }

    [Fact]
    public async Task ParallelFailureWaitsForCancelledSiblingAndKeepsOriginalError()
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        linked.CancelAfter(TimeSpan.FromSeconds(5));
        var stopped = false;
        var error = await Assert.ThrowsAsync<IOException>(() => IntegrationInstaller.InstallParallelAsync(
            async (_, token) =>
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { stopped = true; }
                return Instance();
            }, _ => Task.FromException(new IOException("mod failed")), _progress, linked));
        Assert.True(stopped);
        Assert.Equal("mod failed", error.Message);
    }

    [AvaloniaFact]
    public async Task LoaderTaskWaitsForAllDownloadsAndPropagatesCancellationInBothDirections()
    {
        var manager = Models.Global.GlobalModel.TaskManager;
        foreach (var fromParent in new[] { true, false })
        {
            using var parent = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var count = 0;
            var finished = 0;
            var options = new LeviLamina.PackInstall(_root.FullName, false,
                (_, _, _) => throw new InvalidOperationException("Cancelled files must not be extracted"),
                LoaderManifestAsync, async (_, _, ct) =>
                {
                    if (Interlocked.Increment(ref count) == 3) started.SetResult();
                    try { await Task.Delay(Timeout.Infinite, ct); }
                    finally { Interlocked.Increment(ref finished); }
                });
            var install = TaskInstallLeviLaminaItem.InstallForPackAsync(Instance(), "26.60.14", options, parent.Token);
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5), parent.Token);
                var item = Assert.IsType<TaskInstallLeviLaminaItem>(manager.Tasks.Single().Item);
                Assert.False(item.IsCompleted);
                Assert.Contains("26.60.14", item.Title);
                if (fromParent) parent.Cancel();
                else Assert.True(item.TryCancel());
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => install);
                Assert.Equal(3, finished);
                Assert.True(item.IsCompleted);
                Assert.Empty(manager.Tasks);
            }
            finally { parent.Cancel(); }
        }
    }

    [AvaloniaFact]
    public async Task LoaderFailureStopsBeforeExtractionAndRemovesTask()
    {
        var options = new LeviLamina.PackInstall(_root.FullName, false,
            (_, _, _) => throw new InvalidOperationException("Unexpected extraction"), LoaderManifestAsync,
            (url, _, _) => url.Contains("/PreLoader/") ? Task.FromException(new IOException("PreLoader failed")) : Task.CompletedTask);
        var error = await Assert.ThrowsAsync<IOException>(() => TaskInstallLeviLaminaItem.InstallForPackAsync(
            Instance(), "26.60.14", options, TestContext.Current.CancellationToken));
        Assert.Equal("PreLoader failed", error.Message);
        Assert.Empty(Models.Global.GlobalModel.TaskManager.Tasks);
    }

    [Fact]
    public void ClientPlacementDisambiguatesModsAndCannotSelectAnExternalDirectory()
    {
        foreach (var folder in new[] { "client/Test", "alternate/Test" })
        {
            Put($"unpacked/{folder}/manifest.json", """{"name":"Test","entry":"Test.dll"}""");
            Put($"unpacked/{folder}/Test.dll", "stub");
        }
        var asset = new Asset { Placements = [new Placement { Type = "dir", Src = "./client/Test/", Dest = "mods/Test/" }] };
        var token = TestContext.Current.CancellationToken;
        var selected = IntegrationMods.ResolveModRoot(PathIn("unpacked"), asset, "Test", token);
        Assert.Equal(Path.GetFullPath(PathIn("unpacked/client/Test")), selected.Folder);
        asset.Placements[0].Src = "../client/Test/";
        Assert.Throws<InvalidDataException>(() => IntegrationMods.ResolveModRoot(PathIn("unpacked"), asset, "Test", token));
    }

    [Fact]
    public async Task WinningManifestCancelsOtherRequestAndIgnoresItsLateFailure()
    {
        var late = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken other = default;
        var result = await LeviLamina.RaceManifestsAsync((file, token) =>
        {
            if (file == "lip.toml") return Task.FromResult("""{"version":"26.60.14","variants":[{"label":"client"}]}""");
            other = token;
            return late.Task;
        }, TestContext.Current.CancellationToken);
        Assert.Equal("26.60.14", result?.Version);
        Assert.True(other.IsCancellationRequested);
        late.SetException(new HttpRequestException("HTTP 404"));
        var fallback = await LeviLamina.RaceManifestsAsync((file, _) => file == "lip.toml"
            ? Task.FromException<string>(new HttpRequestException("HTTP 404"))
            : Task.FromResult("""{"version":"1.9.0","variants":[{"label":"client"}]}"""), TestContext.Current.CancellationToken);
        Assert.Equal("1.9.0", fallback?.Version);
        Assert.Null(await LeviLamina.RaceManifestsAsync((_, _) => Task.FromException<string>(new IOException("offline")),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EmptyPackDoesNotRequireTrustAndCancelledExportPreservesPreviousFile()
    {
        var packer = new IntegrationPackager(Instance());
        await packer.ExportAsync(Export(), Package, _progress, TestContext.Current.CancellationToken);
        var saved = File.ReadAllBytes(Package);
        var request = Request(false, false);
        Assert.False(request.Preview.HasMods);
        await Prepare(request);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => packer.ExportAsync(Export(true), Package, new Recorder(cts), cts.Token));
        Assert.Equal(saved, File.ReadAllBytes(Package));
        Assert.Empty(Directory.GetFiles(_root.FullName, "*.tmp"));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("C:/other")]
    [InlineData("/absolute")]
    [InlineData("mods/..\\test")]
    [InlineData("a/file:stream")]
    [InlineData("CON.txt")]
    [InlineData("../")]
    public void RejectsUnsafeEntryNames(string name) => Assert.Throws<InvalidDataException>(() => IntegrationArchive.ValidatePath(name));

    [Fact]
    public async Task RejectsNestedTraversalBeforeInstallingGame()
    {
        await new IntegrationPackager(Instance()).ExportAsync(Export(), Package, _progress, TestContext.Current.CancellationToken);
        using (var zip = ZipFile.Open(Package, ZipArchiveMode.Update))
        using (var stream = zip.CreateEntry("packs/resource_packs/test.mcaddon").Open())
        using (var inner = new ZipArchive(stream, ZipArchiveMode.Create)) inner.CreateEntry("../outside");
        await Assert.ThrowsAsync<InvalidDataException>(() => Prepare(Request()));
        Assert.False(File.Exists(PathIn("stage/outside")));
        Assert.False(Directory.Exists(PathIn("installed")));
    }

    [Fact]
    public async Task RejectsCorruptPayloadAndReplacedLicence()
    {
        var packer = new IntegrationPackager(Instance());
        await packer.ExportAsync(Export(true), Package, _progress, TestContext.Current.CancellationToken);
        var old = Request();
        await packer.ExportAsync(Export(true) with { Licence = "different" }, Package, _progress, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => Prepare(old));
        using (var zip = ZipFile.Open(Package, ZipArchiveMode.Update))
        using (var stream = zip.CreateEntry("worlds/world.mcworld", CompressionLevel.NoCompression).Open())
            stream.Write("test-crc-payload"u8);
        var bytes = File.ReadAllBytes(Package);
        var offset = bytes.AsSpan().IndexOf("test-crc-payload"u8);
        Assert.True(offset >= 0);
        bytes[offset] ^= 1;
        File.WriteAllBytes(Package, bytes);
        using var archive = ZipFile.OpenRead(Package);
        await Assert.ThrowsAsync<InvalidDataException>(() => IntegrationArchive.ExtractAsync(
            archive.GetEntry("worlds/world.mcworld")!, PathIn("corrupt"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SelectedPlayerAndContentFlagsExcludeOtherData()
    {
        const string prefix = "src/config/BedrockBoot2/";
        Put(prefix + "mods/private.dll", "stub");
        Put(prefix + "isolation/Users/111/games/com.mojang/minecraftWorlds/one/level.dat", "first");
        Put(prefix + "isolation/Users/222/games/com.mojang/minecraftWorlds/two/level.dat", "second");
        var request = Export() with { User = "111" };
        request.Include.IsEnableDllFile = request.Include.IsEnableConfig = false;
        await new IntegrationPackager(Instance()).ExportAsync(request, Package, _progress, TestContext.Current.CancellationToken);
        using var zip = ZipFile.OpenRead(Package);
        Assert.NotNull(zip.GetEntry("worlds/one.mcworld"));
        Assert.Null(zip.GetEntry("worlds/two.mcworld"));
        Assert.Null(zip.GetEntry("mods/dll.mods/private.dll"));
        Assert.Null(zip.GetEntry(IntegrationPackager.SettingsFile));
        Assert.False(Directory.Exists(PathIn(prefix + "isolation/Users/Shared")));
    }

    [Fact]
    public void RejectsLegacyAndAmbiguousPackages()
    {
        using (var zip = ZipFile.Open(Package, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("pack.json").Open())) writer.Write("{\"packVersion\":1,\"version\":\"1\"}");
        Assert.Throws<InvalidDataException>(() => IntegrationArchive.Preview(Package));
        using (var zip = ZipFile.Open(Package, ZipArchiveMode.Update)) zip.CreateEntry("PACK.json");
        Assert.Throws<InvalidDataException>(() => IntegrationArchive.Preview(Package));
        Assert.Throws<InvalidDataException>(() => IntegrationArchive.Validate(Export(true).Info, " "));
        var info = Export().Info;
        info.VersionInfo.Version = [1, 1, 1, 1];
        Assert.Throws<InvalidDataException>(() => IntegrationArchive.Validate(info, ""));
    }

    [Fact]
    public void AcceptsBothManifestArrayForms()
    {
        var mods = IntegrationArchive.ParseMods("""
            { "dll.mods":[{"file":"a.dll","type":"hotInject","delay":2,"info":null}],
              "ll.mods":[{"a/Test":{"name":"Test","minLeviLaminaVersion":[1,2,3]}}] }
            """);
        Assert.Equal(2, mods.Dll["a.dll"].Delay);
        Assert.Equal("Test", mods.Levi["a/Test"].Name);
    }

    [Fact]
    public void BuildSelectionRequiresExactVersionAndBuildType()
    {
        var version = Export().Info.VersionInfo;
        var other = new BuildInfo { ID = "1.26.6002", BuildType = MinecraftBuildTypeVersion.UWP };
        var exact = new BuildInfo { ID = "1.26.6002", BuildType = MinecraftBuildTypeVersion.GDK };
        var wrong = new BuildInfo { ID = "1.26.6.002", BuildType = MinecraftBuildTypeVersion.GDK };
        Assert.Same(exact, IntegrationInstaller.Resolve([other, wrong, exact], version, null));
        Assert.Throws<InvalidDataException>(() => IntegrationInstaller.Resolve([wrong, other], version, null));
    }

    [AvaloniaFact]
    public async Task DownloadCompletionIsNotTheFinalResult()
    {
        using var cts = new CancellationTokenSource();
        var failed = new FakeDownload(d => d.ErrorOccurred("error", "failed", new IOException("registered failed"))) { InstallFolder = _root.FullName };
        var item = new TaskDownloadGameItem(failed, "https://example.com/test");
        var error = await Assert.ThrowsAsync<IOException>(() => item.RunForPackAsync(_progress, cts.Token));
        Assert.Equal("registered failed", error.Message);
        var cancelled = new FakeDownload(_ => cts.Cancel()) { InstallFolder = _root.FullName };
        item = new TaskDownloadGameItem(cancelled, "https://example.com/test");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => item.RunForPackAsync(_progress, cts.Token));
        Assert.False(item.IsInstallSucceeded);
        Assert.Empty(Models.Global.GlobalModel.TaskManager.Tasks);
    }

    [AvaloniaFact]
    public async Task PackWaitsForTheRegisteredGameTaskAndReadsItsInstalledConfig()
    {
        var manager = Models.Global.GlobalModel.TaskManager;
        var previous = CoreGlobalModel.Config;
        try
        {
            CoreGlobalModel.Config = new ConfigEntity<ConfigEntry>(PathIn("test.json"), false);
            var instance = Instance("bedrock_versions/Fake Java");
            instance.Info.VersionName = "Fake Java";
            Directory.CreateDirectory(PathIn("bedrock_versions"));
            var registered = false;
            var fake = new FakeDownload(d =>
            {
                registered = manager.Tasks.Any(t => t.Item is TaskDownloadGameItem);
                var path = Core.Models.Helper.GamePackageInstaller.GetInstallDirectory(d.InstallFolder, d.GameName, d.RequireNewInstance);
                Assert.Equal(Path.GetFullPath(instance.VersionPath!), path);
                Put("bedrock_versions/Fake Java/Minecraft.Windows.exe", "stub");
                Put("bedrock_versions/Fake Java/config/BedrockBoot2/config.json", JsonSerializer.Serialize(instance));
            })
            {
                InstallFolder = _root.FullName, GameName = instance.Info.VersionName,
                BuildInfo = new BuildInfo { ID = instance.Info.Version, BuildType = MinecraftBuildTypeVersion.GDK }
            };
            var item = new TaskDownloadGameItem(fake, "https://example.com/game");
            var installed = await item.RunForPackAsync(_progress, TestContext.Current.CancellationToken);
            Assert.True(registered);
            Assert.True(item.IsInstallSucceeded);
            Assert.Equal(Path.GetFullPath(instance.VersionPath!), installed.VersionPath);
            Assert.Equal(instance.Info.VersionName, installed.Info.VersionName);
            Assert.Equal(_root.FullName, installed.VersionsRootPath);
            Assert.Empty(manager.Tasks);
            Assert.Empty(Directory.GetDirectories(_root.FullName, ".mcpint-*"));
            Assert.Throws<IOException>(() => Core.Models.Helper.GamePackageInstaller.GetInstallDirectory(_root.FullName, instance.Info.VersionName, true));
        }
        finally { CoreGlobalModel.Config = previous; }
    }

    [AvaloniaFact]
    public async Task ConfirmationRequiresLicenceTrustAndANewInstanceName()
    {
        using var png = new SKBitmap(16, 16);
        png.Erase(SKColors.Green);
        using var encoded = png.Encode(SKEncodedImageFormat.Png, 100);
        var icon = PathIn("icon.png");
        File.WriteAllBytes(icon, encoded.ToArray());
        Put("src/config/BedrockBoot2/mods/sample.dll", "stub");
        await new IntegrationPackager(Instance()).ExportAsync(Export(true) with { Icon = icon }, Package, _progress, TestContext.Current.CancellationToken);
        var preview = IntegrationArchive.Preview(Package);
        Assert.Equal(encoded.ToArray(), preview.Icon);
        var previous = CoreGlobalModel.Config;
        var window = new Window { Width = 840, Height = 640 };
        try
        {
            CoreGlobalModel.Config = new ConfigEntity<ConfigEntry>(PathIn("test.json"), false);
            CoreGlobalModel.Config.Data.GameFolders = [new() { GameFolderName = "Test", GameFolderPath = _root.FullName }];
            var body = new DialogAddGameInstanceConfigContent(preview);
            var dialog = new DialogGameInstallInfoContent();
            dialog.SetPackOptionsLoading(body);
            dialog.SetPackBuild(new BuildInfo { ID = "1.26.6005.0", BuildType = MinecraftBuildTypeVersion.GDK });
            var host = new DialogContent(new DialogInfo { Content = dialog, CloseButtonText = "Install" });
            window.Content = host;
            window.Show();
            window.UpdateLayout();
            var install = host.FindControl<Button>("CloseBtn")!;
            Assert.False(install.IsEnabled);
            body.FindControl<CheckBox>("AcceptLicence")!.IsChecked = true;
            Assert.False(install.IsEnabled);
            body.FindControl<CheckBox>("TrustMods")!.IsChecked = true;
            Assert.False(install.IsEnabled);
            var forbidden = new GameDownloadUrlInfo { Host = "assets1.xboxlive.cn", Url = "http://assets1.xboxlive.cn/game" };
            var good = new GameDownloadUrlInfo { Host = "example.com", Url = "https://example.com/game" };
            await dialog.PopulateSourcesAsync([forbidden, good], row => Task.FromResult(row.GameDownloadUrlInfo == good));
            Assert.Same(good, dialog.SelectedSource);
            Assert.True(install.IsEnabled);
            Assert.NotNull(body.CreateRequest(Package));
            Directory.CreateDirectory(PathIn("bedrock_versions/雪山"));
            Assert.Null(body.CreateRequest(Package));
            Assert.False(install.IsEnabled);
            body.FindControl<TextBox>("GameName")!.Text = "../escape";
            Assert.Null(body.CreateRequest(Package));
        }
        finally
        {
            window.Close();
            CoreGlobalModel.Config = previous;
        }
    }

    [Fact]
    public async Task AddonContainsTwoIndependentlyClassifiedPacks()
    {
        if (!OperatingSystem.IsWindows()) return;
        await new IntegrationPackager(Instance()).ExportAsync(Export(), Package, _progress, TestContext.Current.CancellationToken);
        using (var zip = ZipFile.Open(Package, ZipArchiveMode.Update))
        using (var stream = zip.CreateEntry("packs/behavior_packs/test.mcaddon").Open())
        using (var inner = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var type in new[] { "resources", "data" })
            {
                using var pack = new ZipArchive(inner.CreateEntry(type + ".mcpack").Open(), ZipArchiveMode.Create);
                using var writer = new StreamWriter(pack.CreateEntry("manifest.json").Open());
                writer.Write(JsonSerializer.Serialize(new { header = new { uuid = Guid.NewGuid() }, modules = new[] { new { type } } }));
            }
        }
        var contents = new IntegrationContents(PathIn("work"), _progress, TestContext.Current.CancellationToken);
        var instance = Instance("new");
        await contents.PrepareAsync(Request(), instance.VersionPath!);
        await contents.ApplyAsync(instance, instance.VersionPath!, null);
        var root = PathIn("new/config/BedrockBoot2/isolation/Users/Shared/games/com.mojang");
        Assert.True(File.Exists(Path.Combine(root, "resource_packs/resources/manifest.json")));
        Assert.True(File.Exists(Path.Combine(root, "behavior_packs/data/manifest.json")));
    }

    [AvaloniaFact]
    public void ExportDocumentsWrapAndScrollInsideTheirEditors()
    {
        var page = new DialogMakeIntegrationPackConfigContent();
        var host = new DialogContent(new DialogInfo { Content = page, CloseButtonText = "Export" });
        var window = new Window { Content = host, Width = 522, Height = 540 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var icon = page.FindControl<TextBox>("IconFile")!;
            var picker = Assert.IsType<Grid>(icon.Parent).Children.OfType<Button>().Single();
            Assert.Equal(icon.Bounds.Height, picker.Bounds.Height);
            Assert.Equal(12, picker.Padding.Left);
            Assert.Equal(picker.Padding.Left, picker.Padding.Right);
            foreach (var name in new[] { "Readme", "Licence" })
            {
                var editor = page.FindControl<TextBox>(name)!;
                Assert.Equal(100, editor.Bounds.Height);
                editor.Text = new string('W', 2000);
                window.UpdateLayout();
                var scroll = editor.GetVisualDescendants().OfType<ScrollViewer>().First();
                Assert.Equal(100, editor.Bounds.Height);
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
                scroll.Offset = new Avalonia.Vector(0, 40);
                Assert.True(scroll.Offset.Y > 0);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task BothTaskCardsRemainRegisteredUntilWorkStops()
    {
        var manager = Models.Global.GlobalModel.TaskManager;
        foreach (var export in new[] { false, true })
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskIntegrationPackItem.Start(export, "test", async (progress, token) =>
            {
                progress.Report(new(45, "running"));
                start.SetResult();
                await finish.Task;
                token.ThrowIfCancellationRequested();
            });
            await start.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var item = Assert.IsType<TaskIntegrationPackItem>(manager.Tasks.Single().Item);
            Assert.True(item.TryCancel());
            Assert.False(item.IsCompleted);
            Assert.Single(manager.Tasks);
            finish.SetResult();
            for (var i = 0; !item.IsCompleted && i < 100; i++) await Task.Delay(10);
            Assert.True(item.IsCompleted);
            Assert.Empty(manager.Tasks);
        }
        var dialog = new DialogMakeIntegrationPackConfigContent(Instance());
        Assert.NotNull(dialog.FindControl<TextBox>("PackName"));
    }

    private sealed class Recorder(CancellationTokenSource? cancel = null) : IProgress<IntegrationProgress>
    {
        public List<double> Values { get; } = [];
        public void Report(IntegrationProgress value)
        {
            Values.Add(value.Progress);
            if (value.Progress >= 5) cancel?.Cancel();
        }
    }

    internal sealed class FakeDownload(Action<IDownload> afterComplete) : IDownload
    {
        public BuildInfo BuildInfo { get; set; } = new();
        public string InstallFolder { get; set; } = "";
        public string GameName { get; set; } = "test";
        public bool RequireNewInstance { get; set; }
        public Func<CancellationToken, Task<string>>? ResolveDownloadUrlAsync { get; set; }
        public bool IsUsePack { get; set; }
        public bool IsCanInstall { get; set; }
        public VersionConfig GameConfig { get; } = new();
        public string? LastComputedMd5 => null;
        public Action<string, DownloadProgressInfo> DownloadProgress { get; set; } = null!;
        public Action<string, double> MergeProgress { get; set; } = null!;
        public Action<string, double> ExtractionProgress { get; set; } = null!;
        public Action<string, DeploymentProgressInfo> DeploymentProgress { get; set; } = null!;
        public Action<string> StatusText { get; set; } = null!;
        public Action<InstallStates> InstallStateChanged { get; set; } = null!;
        public Action<string, string, Exception> ErrorOccurred { get; set; } = null!;
        public Action<VersionConfig> Completed { get; set; } = null!;
        public Task<bool> CheckMD5(string file, CancellationToken token = default, bool showError = true) => throw new NotSupportedException();
        public Task InstallAsync(string url, CancellationToken token = default, bool receiveDownloadLock = false)
        {
            Completed(GameConfig);
            Completed(GameConfig);
            afterComplete(this);
            return Task.CompletedTask;
        }
    }

    public void Dispose() => _root.Delete(true);
}
