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
using BedrockBoot.Models.Pack.Game.Integration;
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
        Config = new() { IsolatedConfig = new() { IsolatedType = ConfigType.Instance }, OtherCommand = "private-arg", IsConsole = true }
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

    [Fact]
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
        await new IntegrationPackager(Instance()).ExportAsync(Export(true), Package, _progress, TestContext.Current.CancellationToken);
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
        Assert.Contains("github.com/Author/Example", File.ReadAllText(Path.Combine(result, "levilamina/ll.mods/Example/.bb/source.json")));
        Assert.Contains("false", File.ReadAllText(Path.Combine(result, "levilamina/config.json")));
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
        var error = await Assert.ThrowsAsync<IOException>(() => item.RunForPackAsync(PathIn("stage"), _progress, cts.Token));
        Assert.Equal("registered failed", error.Message);
        var cancelled = new FakeDownload(_ => cts.Cancel()) { InstallFolder = _root.FullName };
        item = new TaskDownloadGameItem(cancelled, "https://example.com/test");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => item.RunForPackAsync(PathIn("stage"), _progress, cts.Token));
        Assert.False(item.IsInstallSucceeded);
        Assert.Empty(Models.Global.GlobalModel.TaskManager.Tasks);
    }

    [AvaloniaFact]
    public async Task PackWaitsForTheRegisteredGameTaskAndReadsItsInstalledConfig()
    {
        var manager = Models.Global.GlobalModel.TaskManager;
        var stage = Directory.CreateDirectory(PathIn("stage")).FullName;
        var instance = Instance("stage");
        instance.Info.VersionName = "Fake Java";
        var registered = false;
        var fake = new FakeDownload(d =>
        {
            registered = manager.Tasks.Any(t => t.Item is TaskDownloadGameItem);
            Put("stage/Minecraft.Windows.exe", "stub");
            Put("stage/config/BedrockBoot2/config.json", JsonSerializer.Serialize(instance));
        })
        {
            InstallFolder = _root.FullName, GameName = instance.Info.VersionName,
            BuildInfo = new BuildInfo { ID = instance.Info.Version, BuildType = MinecraftBuildTypeVersion.GDK }
        };
        var item = new TaskDownloadGameItem(fake, "https://example.com/game");
        var installed = await item.RunForPackAsync(stage, _progress, TestContext.Current.CancellationToken);
        Assert.True(registered);
        Assert.True(item.IsInstallSucceeded);
        Assert.Equal(stage, installed.VersionPath);
        Assert.Equal(instance.Info.VersionName, installed.Info.VersionName);
        Assert.Equal(_root.FullName, installed.VersionsRootPath);
        Assert.Empty(manager.Tasks);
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

    private sealed class FakeDownload(Action<IDownload> afterComplete) : IDownload
    {
        public BuildInfo BuildInfo { get; set; } = new();
        public string InstallFolder { get; set; } = "";
        public string GameName { get; set; } = "test";
        public string? StagingDirectory { get; set; }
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
