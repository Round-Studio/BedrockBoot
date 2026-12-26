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
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DialogContent.Loader;
using BedrockBoot.Views.DialogContent.Loader.LeviLamina;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;
using Round.SDK.Helper;

namespace BedrockBoot.Models.Pack.DllMods.Loaders;

public class LeviLamina : IModsLoader
{
    private ConfigEntity<LeviLaminaLoaderConfig> _configEntity;
    public Action? OnUpdate { get; set; }
    public IModsManager? ModsManager { get; set; }
    public IModsUpdater? ModUpdater { get; set; }
    public string LoaderName { get; } = "LeviLamina";
    public string LoaderDescription => I18nManager.Instance["Pack.Loader.LeviLamina.Desc"];
    public string InstallName => LoaderName;
    public string InstallDescription => LoaderDescription;
    public string? InstallIconUri => IconUri;
    public string? LoaderWebsite { get; } = "https://levimc.org/";
    public string LoaderIntro => I18nManager.Instance["Pack.Loader.LeviLamina.Intro"];
    public bool CanRemove { get; } = true;
    public bool IsAllowDisabling { get; } = true;
    public string? IconUri { get; } = "avares://BedrockBoot/Assets/Icon/Other/LeviLauncher.png";

    private string _configPath =>
        Path.Combine(GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina", "config.json");

    public string ModsFolder =>
        Path.Combine(GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina", "ll.mods");

    public List<AddonEvent> AddonEvents { get; set; }

    public VersionConfig GameInstance { get; set; }

    public void InitLoader(VersionConfig instance)
    {
        GameInstance = instance;
        ModsManager = new LeviLaminaModsManager() { OnRefresh = OnUpdate };
        ModsManager.Init(GameInstance);
        
        ModUpdater = new LeviLaminaModsUpdater() { ModsManager = this.ModsManager };
        ModUpdater.InitUpdater(GameInstance);
    }

    public static bool IsAbleInstallModLoader(string gameVersion)
    {
        // 同步版仅作兼容：缓存命中时零开销；未命中时是阻塞网络调用，
        // UI 链路请一律走 IsAbleInstallModLoaderAsync
        var db = LeviLaminaVersionDb.Fetch();
        return db?.GetLeviLaminaVersions(gameVersion).Count > 0;
    }

    public static async Task<bool> IsAbleInstallModLoaderAsync(string gameVersion)
    {
        var db = await LeviLaminaVersionDb.FetchAsync();
        return db?.GetLeviLaminaVersions(gameVersion).Count > 0;
    }

    public void PreLaunch()
    {
        var localModsFolder = Path.Combine(GameInstance.VersionPath!, "mods");

        try
        {
            if (Directory.Exists(localModsFolder)) Directory.Delete(localModsFolder, true);
            if (GetIsEnabled()) Directory.CreateSymbolicLink(localModsFolder, ModsFolder);
        }
        catch (Exception exception)
        {
            Console.WriteLine(exception);
        }

        if (!GetIsEnabled()) return;
        
        var bedrockRuntimeData = Path.Combine(GameInstance.VersionPath!, "bedrock_runtime_data");

        if (Directory.Exists(bedrockRuntimeData))
            Directory.Delete(bedrockRuntimeData);

        var preLoadFile = Path.Combine(GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina", "preloader",
            "bin", "PreLoader.dll");
        var bedrockRuntime = Path.Combine(GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina",
            "bedrock_runtime_data");
        File.Copy(preLoadFile, Path.Combine(GameInstance.VersionPath!, "preload", "PreLoader.dll"), true);
        File.Copy(bedrockRuntime, Path.Combine(GameInstance.VersionPath!, "bedrock_runtime_data"), true);
    }

    public async Task<bool> ApplicableInstance()
    {
        var versionDb = await LeviLaminaVersionDb.FetchAsync();
        if (versionDb == null) return false;
        var allVersions = versionDb.Versions.Keys.Select(x => x.Replace(".", "").Replace("0", ""));
        var thisVersion = GameInstance.Info.Version.Replace(".", "").Replace("0", "");

        return allVersions.Contains(thisVersion);
    }

    public string GetInstalledVersion()
    {
        var llModsManifest = Path.Combine(GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina", "ll.mods",
            "LeviLamina", "manifest.json");

        var conf = new ConfigEntity<LocalManifest>(llModsManifest, false);
        return conf.Data.Version;
    }

    public bool IsInstalled() => IsInstallModLoader(GameInstance.VersionPath!);

    public async void Install()
    {
        // 版本库走异步拉取，UI 线程不做同步网络等待（未缓存时 Fetch() 会卡住界面）
        var versionDb = await LeviLaminaVersionDb.FetchAsync();
        var versions = GetInstallVersions(versionDb, GameInstance.Info.Version);
        if (versions is not { Count: > 0 })
        {
            DialogHost.Show(new()
            {
                Title = I18nManager.Instance["Dialog.LeviLamina.ChooseVersion"],
                Content = I18nManager.Instance["Download.Draw.Error.NoUrl"],
                CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
                AccountButton = DialogButtons.CloseButton
            });
            return;
        }

        ShowInstallVersionDialog(versions);
    }

    internal static List<string> GetInstallVersions(LeviLaminaVersionDb? versionDb, string gameVersion)
    {
        if (versionDb?.Versions == null) return [];

        var exact = versionDb.GetLeviLaminaVersions(gameVersion);
        if (exact.Count > 0) return exact;

        var normalized = NormalizeBedrockVersion(gameVersion);
        var key = versionDb.Versions.Keys.FirstOrDefault(x => NormalizeBedrockVersion(x) == normalized);
        return versionDb.GetLeviLaminaVersions(key);
    }

    internal void ShowInstallVersionDialog(List<string> versions)
    {
        var dialog = new DialogChooseLeviLaminaInstallVersionContent(versions);
        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Dialog.LeviLamina.ChooseVersion"],
            Content = dialog,
            CloseButtonText = I18nManager.Instance["Dialog.LoaderView.Action.Install"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            CloseAction = async () => await InstallVersionAsync(dialog.ChooseVersion)
        });
    }

    // 按指定版本安装三件套（LeviLamina 本体 + PreLoader + bedrock-runtime-data），
    // Install（自带版本选择对话框）与游戏安装完成后的接力安装共用。
    // 解压 LeviLamina 本体 zip 前只清空其自身的 LeviLamina 目录，ll.mods 下其余 mod 文件一律保留
    public async Task InstallVersionAsync(string version)
    {
        Console.WriteLine($@"将要安装的 LeviLamina 版本：{version}");

        // 拉取清单期间显示加载框，避免长时间无响应
        var loadingText = new TextBlock
        {
            FontSize = 16,
            Text = $"正在获取 LeviLamina v{version} 清单…"
        };
        var loadingRing = new OnePointUI.Avalonia.Styling.Controls.OnePointControls.ProgressRing
        {
            Width = 36,
            Height = 36,
            Background = Avalonia.Media.Brushes.Transparent
        };
        var loadingPanel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Children = { loadingRing, loadingText }
        };
        loadingText.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        loadingText.Margin = new Avalonia.Thickness(12, 0, 0, 0);

        Dispatcher.UIThread.Invoke(() => DialogHost.Show(new DialogInfo
        {
            Title = "正在安装 LeviLamina",
            Content = loadingPanel
        }));

        // 清单走启动器的 GitHub 加速源下载（与主程序下载一致），不使用 jsdelivr 直链；
        // lip.toml（新格式）与 tooth.json（旧格式）并行竞速，先成功者胜出
        var tooth = await InstallManifestAsync(version);

        Dispatcher.UIThread.Invoke(DialogHost.Close);

        if (tooth == null)
        {
            // lip.toml 与 tooth.json 均获取失败
            DialogHost.Show(new()
            {
                Title = "安装失败",
                Content = $"无法获取 LeviLamina v{version} 的清单文件（lip.toml / tooth.json 均不可达），请检查网络后重试。",
                CloseButtonText = "确定",
                AccountButton = DialogButtons.CloseButton
            });
            return;
        }

        var downloadDialog = new DialogDownloadManagerContent();

        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Task.LeviLamina.Title"],
            Content = downloadDialog
        });

        await downloadDialog.StartDownloadAsync(
            BuildInstallFiles(GameInstance, version, tooth),
            async (url, savePath, progress) =>
            {
                var downloader = new GithubFilesDownloader();
                return await downloader.DownloadAsync(url, savePath, progress);
            },
            (downloadedFiles) =>
            {
                Console.WriteLine(@"所有文件下载完成!");
                Dispatcher.UIThread.Invoke(() =>
                {
                    OnUpdate?.Invoke();
                    DialogHost.Close();
                });
            }
        );
        OnUpdate?.Invoke();
    }

    /// <summary>
    ///     无 UI 安装：清单竞速（lip.toml/tooth.json）+ 三件套并行下载解压，
    ///     进度经 onFileProgress(name, transfer) 回调上报。任务项路径用，不碰 DialogHost。
    /// </summary>
    public static async Task<bool> InstallVersionCoreAsync(VersionConfig instance, string version,
        Action<string, DownloadProgress>? onFileProgress = null)
    {
        try { return await InstallVersionCoreAsync(instance, version, onFileProgress, CancellationToken.None, null); }
        catch (Exception ex)
        {
            Console.WriteLine($@"LeviLamina 安装失败: {ex.Message}");
            return false;
        }
    }

    // 整合包下载到本次独占的暂存目录，解压沿用整合包的路径校验与总大小限制。
    internal sealed record PackInstall(string Temp, bool HasCore,
        Func<string, string, CancellationToken, Task> Extract,
        Func<string, Task<ToothJson?>>? Manifest = null,
        Func<string, string, CancellationToken, Task>? Download = null);

    internal static async Task<bool> InstallVersionCoreAsync(VersionConfig instance, string version,
        Action<string, DownloadProgress>? onFileProgress, CancellationToken token, PackInstall? pack,
        Action<string>? onFileInstalled = null)
    {
        token.ThrowIfCancellationRequested();
        var tooth = pack?.Manifest != null ? await pack.Manifest(version).WaitAsync(token)
            : await FetchToothJsonAsync(version, token);
        token.ThrowIfCancellationRequested();
        if (tooth == null) return false;

        var files = BuildInstallFiles(instance, version, tooth);
        if (pack?.HasCore == true) files.RemoveAll(file => file.Name == "LeviLamina");
        var downloader = new GithubFilesDownloader();
        foreach (var file in files)
        {
            if (pack != null) file.SavePath = Path.Combine(pack.Temp, Path.GetRandomFileName());
            onFileProgress?.Invoke(file.Name, new DownloadProgress());
        }

        var downloads = files.Select(async file =>
        {
            var progress = new Progress<DownloadProgress>(p => onFileProgress?.Invoke(file.Name, p));
            Directory.CreateDirectory(Path.GetDirectoryName(file.SavePath)!);
            if (pack?.Download != null) await pack.Download(file.Url, file.SavePath, token);
            else if (!await downloader.DownloadAsync(file.Url, file.SavePath, progress, token))
            {
                token.ThrowIfCancellationRequested();
                throw new IOException($"{file.Name}: {I18nManager.Instance["Download.Mgr.DownloadFailed"]}");
            }
            token.ThrowIfCancellationRequested();
            onFileProgress?.Invoke(file.Name, new DownloadProgress { TotalBytes = 1, DownloadedBytes = 1 });
        });
        // 所有下载都停止后才能清理暂存区；串行解压，避免多个文件并发写同一目录和展开预算。
        await Task.WhenAll(downloads);
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (pack == null) file.OnComplete?.Invoke(file.SavePath);
            else
            {
                var root = Path.Combine(instance.VersionPath!, "config", "BedrockBoot2", "levilamina");
                var destination = file.Name switch
                {
                    "LeviLamina" => Path.Combine(root, "ll.mods"),
                    "PreLoader" => Path.Combine(root, "preloader"),
                    "BedrockRuntime" => root,
                    _ => throw new InvalidDataException(file.Name)
                };
                await pack.Extract(file.SavePath, destination, token);
            }
            onFileInstalled?.Invoke(file.Name);
        }
        return IsInstallModLoader(instance.VersionPath!);
    }

    // 清单竞速：lip.toml（新格式）与 tooth.json（旧格式）并行，先成功者胜出；全失败返回 null。
    // 纯数据获取，无任何 UI（对话框路径与任务项路径共用）
    private static async Task<ToothJson?> InstallManifestAsync(string version)
    {
        return await FetchToothJsonAsync(version);
    }

    // 组装三件套下载清单：LeviLamina 本体 + PreLoader + bedrock-runtime-data。
    // 解压 LeviLamina 本体 zip 前只清空其自身目录，ll.mods 下其余 mod 文件一律保留。
    // 纯数据组装，无任何 UI（对话框路径与任务项路径共用）
    public static List<DownloadFileTask> BuildInstallFiles(
        VersionConfig instance, string version, ToothJson tooth)
    {
        // 新 lip.toml：变体共用空 label，靠 side = "client" 区分；旧 tooth.json：label = "client"
        var clientDepens = tooth.Variants.First(x =>
            (x.Side == "client" || x.Label == "client") && x.Platform == "win-x64");
        var preLoad = clientDepens.Dependencies["github.com/LiteLDev/PreLoader"];
        var bedrockRuntime = clientDepens.Dependencies["github.com/LiteLDev/bedrock-runtime-data"];

        var releaseUrl =
            $"https://github.com/LiteLDev/LeviLamina/releases/download/v{version}/levilamina-v{version}-client-release-windows-x64.zip";
        var preLoadUrl =
            $"https://github.com/LiteLDev/PreLoader/releases/download/v{preLoad}/preloader-v{preLoad}-windows-x64.zip";
        var bedrockRuntimeUrl =
            $"https://github.com/LiteLDev/bedrock-runtime-data/releases/download/v{bedrockRuntime}/bedrock-runtime-data-v{bedrockRuntime}-windows-x64.zip";

        Console.WriteLine(releaseUrl);
        Console.WriteLine(preLoadUrl);
        Console.WriteLine(bedrockRuntimeUrl);

        return new List<DownloadFileTask>
        {
            new()
            {
                Name = "LeviLamina",
                Url = releaseUrl,
                SavePath = Path.Combine(PathsList.TempPath,
                    $"levilamina-v{version}-client-release-windows-x64.zip"),
                OnComplete = (path) =>
                {
                    var llModsFolder = Path.Combine(instance.VersionPath!, "config", "BedrockBoot2",
                        "levilamina", "ll.mods");
                    // 升级/重装前仅清空 LeviLamina 自身目录，保留 ll.mods 下其余 mod 文件
                    var llCoreDir = Path.Combine(llModsFolder, "LeviLamina");
                    try
                    {
                        if (Directory.Exists(llCoreDir)) Directory.Delete(llCoreDir, true);
                    }
                    catch
                    {
                    }
                    ZipHelper.ExtractZipFile(path, llModsFolder, true);
                }
            },
            new()
            {
                Name = "PreLoader",
                Url = preLoadUrl,
                SavePath = Path.Combine(PathsList.TempPath, $"preloader-v{preLoad}-windows-x64.zip"),
                OnComplete = (path) =>
                {
                    ZipHelper.ExtractZipFile(path, Path.Combine(instance.VersionPath!, "config",
                        "BedrockBoot2",
                        "levilamina",
                        "preloader"), true);
                }
            },
            new()
            {
                Name = "BedrockRuntime",
                Url = bedrockRuntimeUrl,
                SavePath = Path.Combine(PathsList.TempPath,
                    $"bedrock-runtime-data-v{bedrockRuntime}-windows-x64.zip"),
                OnComplete = (path) =>
                {
                    ZipHelper.ExtractZipFile(path, Path.Combine(instance.VersionPath!, "config",
                        "BedrockBoot2",
                        "levilamina"), true);
                }
            }
        };
    }

    // 拉取 LeviLamina 清单并解析：lip.toml（新格式）与 tooth.json（旧格式）并行竞速，先成功者胜出。
    // 下载统一走 GithubFilesDownloader（SourceList 加速源竞速），不使用 jsdelivr 直链
    internal static Task<ToothJson?> FetchToothJsonAsync(string version) => FetchToothJsonAsync(version, CancellationToken.None);

    private static Task<ToothJson?> FetchToothJsonAsync(string version, CancellationToken parent)
    {
        var downloader = new GithubFilesDownloader();
        return RaceManifestsAsync((fileName, token) => FetchManifestTextAsync(downloader, version, fileName, token), parent);
    }

    internal static async Task<ToothJson?> RaceManifestsAsync(Func<string, CancellationToken, Task<string>> fetch,
        CancellationToken parent = default)
    {
        using var race = CancellationTokenSource.CreateLinkedTokenSource(parent);
        var pending = new[] { "lip.toml", "tooth.json" }.Select(file => TryReadAsync(file, race.Token)).ToList();
        while (pending.Count > 0)
        {
            var completed = await Task.WhenAny(pending);
            pending.Remove(completed);
            var result = await completed;
            if (result == null) continue;
            race.Cancel();
            return result;
        }
        return null;

        // 每个候选自己观察下载异常，即使另一个清单已经胜出，迟到的 404 也不会变成未观察异常。
        async Task<ToothJson?> TryReadAsync(string file, CancellationToken token)
        {
            try
            {
                var text = await fetch(file, token);
                var tooth = ToToothJson(LipToml.Parse(text)) ?? JsonSerializer.Deserialize<ToothJson>(text,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (tooth?.Variants is { Length: > 0 }) return tooth;
                throw new InvalidDataException("清单没有可用变体");
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested) Console.WriteLine($@"[LeviLamina] {file}: {ex.Message}");
                return null;
            }
        }
    }

    // 下载单个清单文件内容（临时文件即取即删）
    private static async Task<string> FetchManifestTextAsync(
        GithubFilesDownloader downloader, string version, string fileName, CancellationToken token)
    {
        var tempFile = Path.Combine(PathsList.TempPath, $"levilamina-manifest-{Guid.NewGuid():N}-{fileName}");
        try
        {
            var url = $"https://github.com/LiteLDev/LeviLamina/raw/v{version}/{fileName}";
            if (!await downloader.DownloadAsync(url, tempFile, null, token))
            {
                token.ThrowIfCancellationRequested();
                throw new IOException($"{fileName} 下载失败");
            }
            return await File.ReadAllTextAsync(tempFile, token);
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
            catch
            {
            }
        }
    }

    // LipToml.Parse 产出 LeviConfig，这里转成本文件使用的 ToothJson 模型
    private static ToothJson? ToToothJson(LeviConfig? config)
    {
        if (config == null) return null;

        return new ToothJson
        {
            FormatVersion = config.FormatVersion,
            Tooth = config.Tooth,
            Version = config.Version,
            Info = config.Info == null
                ? null
                : new ToothInfo
                {
                    Name = config.Info.Name,
                    Description = config.Info.Description,
                    Tags = config.Info.Tags?.ToArray(),
                    AvatarUrl = config.Info.AvatarUrl
                },
            Variants = config.Variants?.Select(v => new ToothVariant
            {
                Label = v.Label,
                Side = v.Side,
                Platform = v.Platform,
                Dependencies = v.Dependencies,
                Assets = v.Assets?.Select(a => new ToothAsset
                {
                    Type = a.Type,
                    Urls = a.Urls?.ToArray(),
                    Placements = a.Placements?.Select(p => new ToothPlacement
                    {
                        Type = p.Type,
                        Src = p.Src,
                        Dest = p.Dest
                    }).ToArray()
                }).ToArray(),
                RemoveFiles = v.RemoveFiles?.ToArray(),
                Scripts = v.Scripts == null
                    ? null
                    : new ToothScripts
                    {
                        PostInstall = v.Scripts.PostInstall?.ToArray(),
                        PostUninstall = v.Scripts.PostUninstall?.ToArray()
                    }
            }).ToArray()
        };
    }

    public void Remove()
    {
        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["LeviLamina.Delete.Title"],
            Content = I18nManager.Instance["LeviLamina.Delete.Content"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Delete"],
            CloseButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.PrimaryButton,
            PrimaryAction = () =>
            {
                var llModsFolder = Path.Combine(GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina");
                var localModsFolder = Path.Combine(GameInstance.VersionPath!, "mods");

                try
                {
                    if (Directory.Exists(localModsFolder)) Directory.Delete(localModsFolder, true);
                }
                catch
                {
                }

                try
                {
                    if (Directory.Exists(llModsFolder)) Directory.Delete(llModsFolder, true);
                }
                catch
                {
                }

                OnUpdate?.Invoke();
            }
        });
    }

    public bool CanUpgrade => true;

    public async Task<string?> GetUpgradeTargetAsync()
    {
        if (!IsInstalled()) return null;

        var installed = GetInstalledVersion();
        if (string.IsNullOrEmpty(installed)) return null;

        var latest = await GetLatestCompatibleVersionAsync();
        if (string.IsNullOrEmpty(latest)) return null;

        return LeviLaminaVersionDb.CompareVersions(latest, installed) > 0 ? latest : null;
    }

    public async void Upgrade()
    {
        if (!IsInstalled() || !CanUpgrade) return;

        var installed = GetInstalledVersion();
        if (string.IsNullOrEmpty(installed)) return;

        // 版本库走异步拉取，UI 线程不做同步网络等待
        var versionDb = await LeviLaminaVersionDb.FetchAsync();
        var latest = versionDb?.Versions == null ? null : GetLatestCompatibleVersion(versionDb);

        // 版本库不可用、无适配版本或已是最新时只提示，不再进入安装流程
        if (string.IsNullOrEmpty(latest) || LeviLaminaVersionDb.CompareVersions(latest, installed) <= 0)
        {
            DialogHost.Show(new()
            {
                Title = I18nManager.Instance["Dialog.LeviLamina.Upgrade.Title"],
                Content = I18nManager.Instance["Dialog.LeviLamina.Upgrade.Latest"],
                CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
                AccountButton = DialogButtons.CloseButton
            });
            return;
        }

        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Dialog.LeviLamina.Upgrade.Title"],
            Content = string.Format(I18nManager.Instance["Dialog.LeviLamina.Upgrade.Content"], installed, latest),
            CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = async () => await InstallVersionAsync(latest)
        });
    }

    // 取当前实例适配的最新 LeviLamina 版本；版本库不可用或无适配项时返回 null
    private async Task<string?> GetLatestCompatibleVersionAsync()
    {
        var versionDb = await LeviLaminaVersionDb.FetchAsync();
        return versionDb?.Versions == null ? null : GetLatestCompatibleVersion(versionDb);
    }

    private string? GetLatestCompatibleVersion(LeviLaminaVersionDb versionDb)
    {
        // 与 ApplicableInstance/Install 一致的归一化匹配实例对应的 bedrock 版本键
        var key = versionDb.Versions.Keys.FirstOrDefault(x =>
            NormalizeBedrockVersion(x) == NormalizeBedrockVersion(GameInstance.Info.Version));
        return key == null ? null : versionDb.GetLatestLeviLaminaVersion(key);
    }

    private static string NormalizeBedrockVersion(string version) =>
        version.Replace(".", "").Replace("0", "");

    public void ViewInfo()
    {
        DialogLoaderViewContent.Show(this);
    }

    public bool GetIsEnabled()
    {
        if (_configEntity == null)
            _configEntity = new(_configPath);

        if (!IsInstalled())
            return false;

        return _configEntity.Data.IsEnable;
    }

    public void SetIsEnabled(bool isEnabled)
    {
        if (_configEntity == null)
            _configEntity = new(_configPath);

        _configEntity.Data.IsEnable = isEnabled;
        _configEntity.Save();
    }

    public static bool IsInstallModLoader(string path)
    {
        var preLoadFile = Path.Combine(path, "config", "BedrockBoot2", "levilamina", "preloader",
            "bin", "PreLoader.dll");
        var bedrockRuntime = Path.Combine(path, "config", "BedrockBoot2", "levilamina",
            "bedrock_runtime_data");
        var levilaminaMainFile = Path.Combine(path, "config", "BedrockBoot2", "levilamina",
            "ll.mods", "LeviLamina", "LeviLamina.dll");

        return File.Exists(preLoadFile) && File.Exists(bedrockRuntime) && File.Exists(levilaminaMainFile);
    }
}

public class LeviLaminaLoaderConfig
{
    [JsonPropertyName("isEnable")] public bool IsEnable { get; set; } = true;
}

public class ToothJson
{
    [JsonPropertyName("format_version")] public int FormatVersion { get; set; }
    [JsonPropertyName("format_uuid")] public string FormatUuid { get; set; }
    [JsonPropertyName("tooth")] public string Tooth { get; set; }
    [JsonPropertyName("version")] public string Version { get; set; }
    [JsonPropertyName("info")] public ToothInfo Info { get; set; }
    [JsonPropertyName("variants")] public ToothVariant[] Variants { get; set; }
}

public class ToothInfo
{
    [JsonPropertyName("name")] public string Name { get; set; }
    [JsonPropertyName("description")] public string Description { get; set; }
    [JsonPropertyName("tags")] public string[] Tags { get; set; }
    [JsonPropertyName("avatar_url")] public string AvatarUrl { get; set; }
}

public class ToothVariant
{
    [JsonPropertyName("label")] public string? Label { get; set; }

    // lip.toml（format = 4）新增：区分 client / server，替代旧的 label = "client" 约定
    [JsonPropertyName("side")] public string? Side { get; set; }

    [JsonPropertyName("platform")] public string Platform { get; set; }
    [JsonPropertyName("dependencies")] public Dictionary<string, string> Dependencies { get; set; }
    [JsonPropertyName("assets")] public ToothAsset[] Assets { get; set; }
    [JsonPropertyName("remove_files")] public string[] RemoveFiles { get; set; }
    [JsonPropertyName("scripts")] public ToothScripts Scripts { get; set; }
}

public class ToothAsset
{
    [JsonPropertyName("type")] public string Type { get; set; }
    [JsonPropertyName("urls")] public string[] Urls { get; set; }
    [JsonPropertyName("placements")] public ToothPlacement[] Placements { get; set; }
}

public class ToothPlacement
{
    [JsonPropertyName("type")] public string Type { get; set; }
    [JsonPropertyName("src")] public string Src { get; set; }
    [JsonPropertyName("dest")] public string Dest { get; set; }
}

public class ToothScripts
{
    [JsonPropertyName("post_install")] public string[] PostInstall { get; set; }
    [JsonPropertyName("post_uninstall")] public string[] PostUninstall { get; set; }
}