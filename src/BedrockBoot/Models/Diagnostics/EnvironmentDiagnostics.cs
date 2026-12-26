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
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Isolation;
using CoreGlobal = BedrockBoot.Core.Global.GlobalModel;
using UiGlobal = BedrockBoot.Models.Global.GlobalModel;
#if WINDOWS
using Microsoft.Win32;
using Windows.Management.Deployment;
#endif

namespace BedrockBoot.Models.Diagnostics;

public enum DiagnosticCategory
{
    XboxServices,
    UwpPackages,
    SystemAndDisk,
    Network,
    LauncherHealth
}

public enum DiagnosticSeverity
{
    Pending,
    Running,
    Pass,
    Warning,
    Error,
    Skipped
}

public enum DiagnosticActionKind
{
    None,
    OpenServicesMsc,
    OpenUwpUninstall,
    OpenWindowsDevSettings,
    OpenWindowsTimeSettings,
    OpenFolder,
    OpenVcRedistUrl,
    RepairWindowsService,
    OpenGamingServicesStore,
    DownloadPreLoad
}

public sealed class DiagnosticItem
{
    public required string Id { get; init; }
    public required DiagnosticCategory Category { get; init; }
    public required string Title { get; init; }
    public DiagnosticSeverity Status { get; set; } = DiagnosticSeverity.Pending;
    public string Summary { get; set; } = "";
    public string? Detail { get; set; }
    public string? Suggestion { get; set; }
    public DiagnosticActionKind ActionKind { get; set; } = DiagnosticActionKind.None;
    public string? ActionLabel { get; set; }
    public string? ActionTarget { get; set; }
    public long? DurationMs { get; set; }
}

public static partial class EnvironmentDiagnostics
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static I18nManager I18n => I18nManager.Instance;

    public const string VcRedistDownloadUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
    public const string GamingServicesStoreUri = "ms-windows-store://pdp/?productid=9MWPM2CQNLHN";

    public static List<DiagnosticItem> CreateCheckCatalog()
    {
        var items = new List<DiagnosticItem>();

#if WINDOWS
        items.Add(new DiagnosticItem
        {
            Id = "xbox-XblAuthManager",
            Category = DiagnosticCategory.XboxServices,
            Title = I18n["Diagnostics.Check.XboxAuth.Title"]
        });
        items.Add(new DiagnosticItem
        {
            Id = "xbox-XblGameSave",
            Category = DiagnosticCategory.XboxServices,
            Title = I18n["Diagnostics.Check.XboxGameSave.Title"]
        });
        items.Add(new DiagnosticItem
        {
            Id = "xbox-XboxNetApiSvc",
            Category = DiagnosticCategory.XboxServices,
            Title = I18n["Diagnostics.Check.XboxNet.Title"]
        });
        items.Add(new DiagnosticItem
        {
            Id = "xbox-GamingServices",
            Category = DiagnosticCategory.XboxServices,
            Title = I18n["Diagnostics.Check.GamingServices.Title"]
        });

        items.Add(new DiagnosticItem
        {
            Id = "uwp-minecraft",
            Category = DiagnosticCategory.UwpPackages,
            Title = I18n["Diagnostics.Check.UwpMinecraft.Title"]
        });
        items.Add(new DiagnosticItem
        {
            Id = "uwp-gamingservices",
            Category = DiagnosticCategory.UwpPackages,
            Title = I18n["Diagnostics.Check.UwpGamingServices.Title"]
        });
#endif

        items.Add(new DiagnosticItem
        {
            Id = "sys-os",
            Category = DiagnosticCategory.SystemAndDisk,
            Title = I18n["Diagnostics.Check.Os.Title"]
        });
#if WINDOWS
        items.Add(new DiagnosticItem
        {
            Id = "sys-devmode",
            Category = DiagnosticCategory.SystemAndDisk,
            Title = I18n["Diagnostics.Check.DevMode.Title"]
        });
        items.Add(new DiagnosticItem
        {
            Id = "sys-vcredist",
            Category = DiagnosticCategory.SystemAndDisk,
            Title = I18n["Diagnostics.Check.VcRedist.Title"]
        });
#endif
        items.Add(new DiagnosticItem
        {
            Id = "sys-disk",
            Category = DiagnosticCategory.SystemAndDisk,
            Title = I18n["Diagnostics.Check.Disk.Title"]
        });

        items.Add(new DiagnosticItem
        {
            Id = "net-github",
            Category = DiagnosticCategory.Network,
            Title = "GitHub API"
        });
        items.Add(new DiagnosticItem
        {
            Id = "net-xbox",
            Category = DiagnosticCategory.Network,
            Title = "Xbox Live Auth"
        });
        items.Add(new DiagnosticItem
        {
            Id = "net-curseforge",
            Category = DiagnosticCategory.Network,
            Title = "CurseForge"
        });

        items.Add(new DiagnosticItem
        {
            Id = "launcher-folders",
            Category = DiagnosticCategory.LauncherHealth,
            Title = I18n["Diagnostics.Check.GameFolders.Title"]
        });
        items.Add(new DiagnosticItem
        {
            Id = "launcher-instance",
            Category = DiagnosticCategory.LauncherHealth,
            Title = I18n["Diagnostics.Check.SelectedInstance.Title"]
        });
#if WINDOWS
        items.Add(new DiagnosticItem
        {
            Id = "launcher-preload",
            Category = DiagnosticCategory.LauncherHealth,
            Title = "PreLoad.NET"
        });
#endif

        return items;
    }

    public static async Task RunAllAsync(
        IReadOnlyList<DiagnosticItem> items,
        Action<DiagnosticItem> onItemUpdated,
        CancellationToken cancellationToken)
    {
        var tasks = items.Select(item => ExecuteItemAsync(item, onItemUpdated, cancellationToken));
        await Task.WhenAll(tasks);
    }

    public static Task RunSingleAsync(
        DiagnosticItem item,
        Action<DiagnosticItem> onItemUpdated,
        CancellationToken cancellationToken)
        => ExecuteItemAsync(item, onItemUpdated, cancellationToken);

    private static async Task ExecuteItemAsync(
        DiagnosticItem item,
        Action<DiagnosticItem> onItemUpdated,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return;

        item.Status = DiagnosticSeverity.Running;
        item.Summary = I18n["Diagnostics.Status.Running"];
        item.Detail = null;
        item.Suggestion = null;
        item.ActionKind = DiagnosticActionKind.None;
        item.ActionLabel = null;
        item.ActionTarget = null;
        item.DurationMs = null;
        onItemUpdated(item);

        var sw = Stopwatch.StartNew();
        try
        {
            await Task.Run(() => DispatchCheckAsync(item, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            item.Status = DiagnosticSeverity.Skipped;
            item.Summary = I18n["Diagnostics.Status.Cancelled"];
        }
        catch (Exception ex)
        {
            item.Status = DiagnosticSeverity.Error;
            item.Summary = I18n["Diagnostics.Status.Error"];
            item.Detail = ex.Message;
        }
        finally
        {
            sw.Stop();
            item.DurationMs = sw.ElapsedMilliseconds;
            onItemUpdated(item);
        }
    }

    private static async Task DispatchCheckAsync(DiagnosticItem item, CancellationToken ct)
    {
        switch (item.Id)
        {
#if WINDOWS
            case "xbox-XblAuthManager":
                CheckWindowsService(item, "XblAuthManager", isOnDemand: false, isRequired: true);
                break;
            case "xbox-XblGameSave":
                CheckWindowsService(item, "XblGameSave", isOnDemand: true, isRequired: false);
                break;
            case "xbox-XboxNetApiSvc":
                CheckWindowsService(item, "XboxNetApiSvc", isOnDemand: true, isRequired: false);
                break;
            case "xbox-GamingServices":
                CheckWindowsService(item, "GamingServices", isOnDemand: false, isRequired: true);
                break;
            case "uwp-minecraft":
                CheckUwpMinecraftPackages(item);
                break;
            case "uwp-gamingservices":
                CheckUwpGamingServices(item);
                break;
            case "sys-devmode":
                CheckWindowsDeveloperMode(item);
                break;
            case "sys-vcredist":
                CheckVcRedistX64(item);
                break;
            case "launcher-preload":
                CheckPreLoadComponent(item);
                break;
#endif
            case "sys-os":
                CheckOperatingSystem(item);
                break;
            case "sys-disk":
                CheckDiskSpace(item);
                break;
            case "net-github":
                await CheckEndpointAsync(item, "https://api.github.com", ct);
                break;
            case "net-xbox":
                await CheckEndpointAsync(item, "https://user.auth.xboxlive.com", ct);
                break;
            case "net-curseforge":
                await CheckEndpointAsync(item, "https://www.curseforge.com", ct);
                break;
            case "launcher-folders":
                CheckGameFolders(item);
                break;
            case "launcher-instance":
                await CheckSelectedInstanceAsync(item);
                break;
            default:
                item.Status = DiagnosticSeverity.Skipped;
                item.Summary = I18n["Diagnostics.Status.Skipped"];
                break;
        }
    }

    private static void CheckOperatingSystem(DiagnosticItem item)
    {
        var osDesc = RuntimeInformation.OSDescription.Trim();
        var arch = RuntimeInformation.OSArchitecture.ToString();
        var detail = $"{osDesc} ({arch}) · BedrockBoot {UiGlobal.BodyVersion}";

        item.Detail = detail;

#if WINDOWS
        var build = Environment.OSVersion.Version.Build;
        if (Environment.OSVersion.Version.Major == 10 && build < 19041)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = string.Format(I18n["Diagnostics.Result.OsOutdated"], build);
            item.Suggestion = I18n["Diagnostics.Suggest.UpdateWindows"];
            return;
        }
#endif

        item.Status = DiagnosticSeverity.Pass;
        item.Summary = $"{osDesc} · {arch}";
    }

    private static void CheckDiskSpace(DiagnosticItem item)
    {
        var folder = CoreGlobal.Config.Data.GameFolders.Count > 0 &&
                     CoreGlobal.Config.Data.GameFolderSelIndex >= 0 &&
                     CoreGlobal.Config.Data.GameFolderSelIndex < CoreGlobal.Config.Data.GameFolders.Count
            ? CoreGlobal.Config.Data.GameFolders[CoreGlobal.Config.Data.GameFolderSelIndex].GameFolderPath
            : AppContext.BaseDirectory;

        if (string.IsNullOrWhiteSpace(folder)) folder = AppContext.BaseDirectory;

        var root = Path.GetPathRoot(Path.GetFullPath(folder));
        if (string.IsNullOrEmpty(root))
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.DiskUnknown"];
            return;
        }

        var drive = new DriveInfo(root);
        var freeGb = drive.AvailableFreeSpace / (1024d * 1024d * 1024d);
        var totalGb = drive.TotalSize / (1024d * 1024d * 1024d);

        item.Detail = $"{drive.Name} · {folder}";
        item.ActionKind = DiagnosticActionKind.OpenFolder;
        item.ActionLabel = I18n["Diagnostics.Action.OpenFolder"];
        item.ActionTarget = Directory.Exists(folder) ? folder : root;

        if (freeGb < 2)
        {
            item.Status = DiagnosticSeverity.Error;
            item.Summary = string.Format(I18n["Diagnostics.Result.DiskCritical"], freeGb, totalGb);
            item.Suggestion = I18n["Diagnostics.Suggest.FreeDiskSpace"];
        }
        else if (freeGb < 10)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = string.Format(I18n["Diagnostics.Result.DiskLow"], freeGb, totalGb);
            item.Suggestion = I18n["Diagnostics.Suggest.FreeDiskSpace"];
        }
        else
        {
            item.Status = DiagnosticSeverity.Pass;
            item.Summary = string.Format(I18n["Diagnostics.Result.DiskOk"], freeGb, totalGb);
        }
    }

    private static async Task CheckEndpointAsync(DiagnosticItem item, string url, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(5));

        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            req.Headers.UserAgent.ParseAdd("BedrockBoot-Diagnostics/1.0");

            using var resp = await SharedHttpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            sw.Stop();

            item.Status = DiagnosticSeverity.Pass;
            item.Summary = string.Format(I18n["Diagnostics.Result.NetworkOk"], sw.ElapsedMilliseconds);
            item.Detail = $"{url} · HTTP {(int)resp.StatusCode}";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.NetworkTimeout"];
            item.Detail = url;
            item.Suggestion = I18n["Diagnostics.Suggest.CheckNetwork"];
        }
        catch (HttpRequestException ex)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.NetworkFail"];
            item.Detail = $"{url} · {ex.Message}";
            item.Suggestion = I18n["Diagnostics.Suggest.CheckNetwork"];
        }
    }

    private static void CheckGameFolders(DiagnosticItem item)
    {
        var folders = CoreGlobal.Config.Data.GameFolders;
        if (folders.Count == 0)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.NoGameFolder"];
            item.Suggestion = I18n["Diagnostics.Suggest.AddGameFolder"];
            return;
        }

        var missing = folders
            .Where(f => string.IsNullOrWhiteSpace(f.GameFolderPath) || !Directory.Exists(f.GameFolderPath))
            .ToList();

        if (missing.Count > 0)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = string.Format(I18n["Diagnostics.Result.GameFolderMissing"], missing.Count, folders.Count);
            item.Detail = string.Join("; ", missing.Select(m => m.GameFolderPath));
            item.Suggestion = I18n["Diagnostics.Suggest.FixGameFolder"];
            return;
        }

        item.Status = DiagnosticSeverity.Pass;
        item.Summary = string.Format(I18n["Diagnostics.Result.GameFoldersOk"], folders.Count);
        item.Detail = string.Join(" | ", folders.Select(f => f.GameFolderPath));
    }

    private static async Task CheckSelectedInstanceAsync(DiagnosticItem item)
    {
        var data = CoreGlobal.Config.Data;
        if (data.GameFolders.Count == 0 || data.GameFolderSelIndex < 0 || data.GameFolderSelIndex >= data.GameFolders.Count)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.NoSelectedInstance"];
            return;
        }

        var folder = data.GameFolders[data.GameFolderSelIndex];
        if (!Directory.Exists(folder.GameFolderPath))
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.NoSelectedInstance"];
            item.Detail = folder.GameFolderPath;
            return;
        }

        var versions = await GameInfoHelper.GetVersionConfigsAsync(folder.GameFolderPath);
        if (versions.Count == 0)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.NoSelectedInstance"];
            item.Detail = folder.GameFolderPath;
            return;
        }

        var idx = folder.GameSelIndex;
        if (idx < 0 || idx >= versions.Count) idx = 0;
        var version = versions[idx];

        var versionPathExists = !string.IsNullOrWhiteSpace(version.VersionPath) && Directory.Exists(version.VersionPath);
        var dataPath = IsolationCore.GetRealPath(version);
        var dataPathExists = !string.IsNullOrWhiteSpace(dataPath) && Directory.Exists(dataPath);

        item.Detail = $"{version.Info.VersionName} ({version.Info.Version}) · {version.VersionPath}";
        item.ActionKind = DiagnosticActionKind.OpenFolder;
        item.ActionLabel = I18n["Diagnostics.Action.OpenFolder"];
        item.ActionTarget = versionPathExists ? version.VersionPath : folder.GameFolderPath;

        if (!versionPathExists)
        {
            item.Status = DiagnosticSeverity.Error;
            item.Summary = I18n["Diagnostics.Result.InstancePathMissing"];
            item.Suggestion = I18n["Diagnostics.Suggest.ReinstallInstance"];
            return;
        }

        if (!dataPathExists)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = string.Format(I18n["Diagnostics.Result.InstanceDataPending"], version.Info.VersionName);
            item.Detail += $"\n{dataPath}";
            return;
        }

        item.Status = DiagnosticSeverity.Pass;
        item.Summary = string.Format(I18n["Diagnostics.Result.InstanceOk"], version.Info.VersionName);
    }

#if WINDOWS
    private static void CheckPreLoadComponent(DiagnosticItem item)
    {
        var dllPath = BedrockBoot.Models.Global.PathsList.PreLoadDllPath;
        if (!File.Exists(dllPath))
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.PreLoadMissing"];
            item.Detail = dllPath;
            item.Suggestion = I18n["Diagnostics.Suggest.PreLoadMissing"];
            item.ActionKind = DiagnosticActionKind.DownloadPreLoad;
            item.ActionLabel = I18n["Diagnostics.Action.Fix"];
            return;
        }

        var version = PreLoadDependencyHelper.GetLocalVersion();
        item.Status = DiagnosticSeverity.Pass;
        item.Summary = string.IsNullOrWhiteSpace(version)
            ? I18n["Diagnostics.Result.PreLoadOk"]
            : string.Format(I18n["Diagnostics.Result.PreLoadOkVersion"], version);
        item.Detail = dllPath;
    }

    private static void CheckWindowsDeveloperMode(DiagnosticItem item)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock");
            var val = key?.GetValue("AllowDevelopmentWithoutDevLicense");
            var enabled = val is int intVal && intVal == 1;

            if (enabled)
            {
                item.Status = DiagnosticSeverity.Pass;
                item.Summary = I18n["Diagnostics.Result.DevModeOn"];
            }
            else
            {
                item.Status = DiagnosticSeverity.Warning;
                item.Summary = I18n["Diagnostics.Result.DevModeOff"];
                item.Suggestion = I18n["Diagnostics.Suggest.EnableDevMode"];
                item.ActionKind = DiagnosticActionKind.OpenWindowsDevSettings;
                item.ActionLabel = I18n["Diagnostics.Action.OpenSettings"];
            }
        }
        catch (Exception ex)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Status.Error"];
            item.Detail = ex.Message;
        }
    }

    private static void CheckVcRedistX64(DiagnosticItem item)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
            var installed = key?.GetValue("Installed") is int i && i == 1;
            var version = key?.GetValue("Version")?.ToString();

            if (installed)
            {
                item.Status = DiagnosticSeverity.Pass;
                item.Summary = string.IsNullOrWhiteSpace(version)
                    ? I18n["Diagnostics.Result.VcRedistOk"]
                    : string.Format(I18n["Diagnostics.Result.VcRedistOkVersion"], version);
            }
            else
            {
                item.Status = DiagnosticSeverity.Error;
                item.Summary = I18n["Diagnostics.Result.VcRedistMissing"];
                item.Suggestion = I18n["Diagnostics.Suggest.InstallVcRedist"];
                item.ActionKind = DiagnosticActionKind.OpenVcRedistUrl;
                item.ActionLabel = I18n["Diagnostics.Action.Download"];
            }
        }
        catch (Exception ex)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Status.Error"];
            item.Detail = ex.Message;
        }
    }

    private static void CheckUwpMinecraftPackages(DiagnosticItem item)
    {
        try
        {
            var pm = new PackageManager();
            var found = new List<string>();
            foreach (var familyName in new[] { "Microsoft.MinecraftUWP_8wekyb3d8bbwe", "Microsoft.MinecraftWindowsBeta_8wekyb3d8bbwe" })
            {
                var pkgs = pm.FindPackagesForUser(string.Empty, familyName);
                foreach (var pkg in pkgs)
                {
                    var v = pkg.Id.Version;
                    found.Add($"{pkg.Id.Name} {v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
                }
            }

            if (found.Count > 0)
            {
                item.Status = DiagnosticSeverity.Warning;
                item.Summary = string.Format(I18n["Diagnostics.Result.UwpConflict"], found.Count);
                item.Detail = string.Join("; ", found);
                item.Suggestion = I18n["Diagnostics.Suggest.UwpConflict"];
                item.ActionKind = DiagnosticActionKind.OpenUwpUninstall;
                item.ActionLabel = I18n["Diagnostics.Action.UninstallUwp"];
            }
            else
            {
                item.Status = DiagnosticSeverity.Pass;
                item.Summary = I18n["Diagnostics.Result.UwpClean"];
            }
        }
        catch (Exception ex)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Status.Error"];
            item.Detail = ex.Message;
        }
    }

    private static void CheckUwpGamingServices(DiagnosticItem item)
    {
        try
        {
            var pm = new PackageManager();
            var pkgs = pm.FindPackagesForUser(string.Empty, "Microsoft.GamingServices_8wekyb3d8bbwe").ToList();
            if (pkgs.Count > 0)
            {
                var v = pkgs[0].Id.Version;
                item.Status = DiagnosticSeverity.Pass;
                item.Summary = string.Format(I18n["Diagnostics.Result.GamingServicesPkgOk"],
                    $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
            }
            else
            {
                item.Status = DiagnosticSeverity.Error;
                item.Summary = I18n["Diagnostics.Result.GamingServicesPkgMissing"];
                item.Suggestion = I18n["Diagnostics.Suggest.InstallGamingServices"];
                item.ActionKind = DiagnosticActionKind.OpenGamingServicesStore;
                item.ActionLabel = I18n["Diagnostics.Action.InstallStore"];
            }
        }
        catch (Exception ex)
        {
            item.Status = DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Status.Error"];
            item.Detail = ex.Message;
        }
    }

    private static void CheckWindowsService(DiagnosticItem item, string serviceName, bool isOnDemand, bool isRequired)
    {
        var startType = ReadServiceStartType(serviceName);
        var state = QueryServiceCurrentState(serviceName);

        if (state == null && startType == null)
        {
            item.Status = isRequired ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
            item.Summary = I18n["Diagnostics.Result.ServiceMissing"];
            item.Detail = serviceName;
            item.Suggestion = I18n["Diagnostics.Suggest.CheckServices"];
            item.ActionKind = DiagnosticActionKind.OpenServicesMsc;
            item.ActionLabel = I18n["Diagnostics.Action.OpenServices"];
            return;
        }

        var startLabel = startType switch
        {
            2 => I18n["Diagnostics.ServiceStart.Auto"],
            3 => I18n["Diagnostics.ServiceStart.Manual"],
            4 => I18n["Diagnostics.ServiceStart.Disabled"],
            _ => I18n["Diagnostics.ServiceStart.Unknown"]
        };

        var stateLabel = state switch
        {
            4 => I18n["Diagnostics.ServiceState.Running"],
            1 => I18n["Diagnostics.ServiceState.Stopped"],
            2 => I18n["Diagnostics.ServiceState.StartPending"],
            3 => I18n["Diagnostics.ServiceState.StopPending"],
            _ => I18n["Diagnostics.ServiceState.Unknown"]
        };

        item.Detail = $"{serviceName} · {stateLabel} ({startLabel})";
        item.ActionKind = DiagnosticActionKind.OpenServicesMsc;
        item.ActionLabel = I18n["Diagnostics.Action.OpenServices"];

        if (startType == 4)
        {
            item.Status = DiagnosticSeverity.Error;
            item.Summary = I18n["Diagnostics.Result.ServiceDisabled"];
            item.Suggestion = I18n["Diagnostics.Suggest.EnableService"];
            item.ActionKind = DiagnosticActionKind.RepairWindowsService;
            item.ActionLabel = I18n["Diagnostics.Action.Fix"];
            item.ActionTarget = serviceName;
            return;
        }

        if (state == 4)
        {
            item.Status = DiagnosticSeverity.Pass;
            item.Summary = $"{stateLabel} ({startLabel})";
            return;
        }

        if (isOnDemand && startType == 3)
        {
            item.Status = DiagnosticSeverity.Pass;
            item.Summary = $"{stateLabel} ({startLabel})";
            return;
        }

        item.Status = DiagnosticSeverity.Warning;
        item.Summary = $"{stateLabel} ({startLabel})";
        item.Suggestion = I18n["Diagnostics.Suggest.StartService"];
        item.ActionKind = DiagnosticActionKind.RepairWindowsService;
        item.ActionLabel = I18n["Diagnostics.Action.Fix"];
        item.ActionTarget = serviceName;
    }

    public static async Task<bool> RepairWindowsServicesElevatedAsync(IEnumerable<string> serviceNames)
    {
        var validNames = serviceNames
            .Where(s => !string.IsNullOrWhiteSpace(s) && ServiceNameRegex().IsMatch(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (validNames.Count == 0) return false;

        var commands = string.Join(" & ",
            validNames.Select(svc => $"sc config {svc} start= demand & sc start {svc}"));

        return await Task.Run(() =>
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c {commands}",
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                proc?.WaitForExit();
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return false;
            }
        });
    }

    [GeneratedRegex(@"^[A-Za-z0-9_]+$")]
    private static partial Regex ServiceNameRegex();

    private static int? ReadServiceStartType(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Services\{serviceName}");
            return key?.GetValue("Start") is int start ? start : null;
        }
        catch
        {
            return null;
        }
    }

    private static uint? QueryServiceCurrentState(string serviceName)
    {
        const uint scManagerConnect = 0x0001;
        const uint serviceQueryStatus = 0x0004;

        var scm = OpenSCManagerW(null, null, scManagerConnect);
        if (scm == IntPtr.Zero) return null;

        try
        {
            var svc = OpenServiceW(scm, serviceName, serviceQueryStatus);
            if (svc == IntPtr.Zero) return null;

            try
            {
                return QueryServiceStatus(svc, out var status) ? status.dwCurrentState : null;
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr scObject);
#endif

    public static string BuildSanitizedMarkdownReport(IReadOnlyList<DiagnosticItem> items)
    {
        var sb = new StringBuilder();
        var pass = items.Count(x => x.Status == DiagnosticSeverity.Pass);
        var warn = items.Count(x => x.Status == DiagnosticSeverity.Warning);
        var err = items.Count(x => x.Status == DiagnosticSeverity.Error);

        sb.AppendLine("# BedrockBoot Environment Diagnostics Report");
        sb.AppendLine();
        sb.AppendLine($"- **Time**: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"- **OS**: {RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"- **Launcher**: BedrockBoot {UiGlobal.BodyVersion}");
        sb.AppendLine($"- **Summary**: Pass {pass} / Warning {warn} / Error {err}");
        sb.AppendLine();

        foreach (var group in items.GroupBy(x => x.Category))
        {
            sb.AppendLine($"## {GetCategoryDisplayName(group.Key)}");
            sb.AppendLine();
            foreach (var item in group)
            {
                var badge = item.Status switch
                {
                    DiagnosticSeverity.Pass => "[PASS]",
                    DiagnosticSeverity.Warning => "[WARN]",
                    DiagnosticSeverity.Error => "[ERROR]",
                    DiagnosticSeverity.Skipped => "[SKIP]",
                    _ => "[PENDING]"
                };
                var latency = item.DurationMs.HasValue ? $" ({item.DurationMs.Value} ms)" : "";
                sb.AppendLine($"- {badge} **{item.Title}**: {item.Summary}{latency}");
                if (!string.IsNullOrWhiteSpace(item.Detail))
                    sb.AppendLine($"  - Detail: `{item.Detail.Replace("\n", " | ")}`");
                if (!string.IsNullOrWhiteSpace(item.Suggestion))
                    sb.AppendLine($"  - Suggestion: {item.Suggestion}");
            }
            sb.AppendLine();
        }

        return SanitizeText(sb.ToString());
    }

    public static string GetCategoryDisplayName(DiagnosticCategory category) => category switch
    {
        DiagnosticCategory.XboxServices => I18n["Diagnostics.Category.XboxServices"],
        DiagnosticCategory.UwpPackages => I18n["Diagnostics.Category.UwpPackages"],
        DiagnosticCategory.SystemAndDisk => I18n["Diagnostics.Category.SystemAndDisk"],
        DiagnosticCategory.Network => I18n["Diagnostics.Category.Network"],
        DiagnosticCategory.LauncherHealth => I18n["Diagnostics.Category.LauncherHealth"],
        _ => category.ToString()
    };

    public static string SanitizeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var result = text;
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            result = result.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            var slashProfile = userProfile.Replace('\\', '/');
            result = result.Replace(slashProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        result = XuidRegex().Replace(result, "$1****$2");
        return result;
    }

    [GeneratedRegex(@"\b(\d{4})\d{8}(\d{4})\b")]
    private static partial Regex XuidRegex();
}
