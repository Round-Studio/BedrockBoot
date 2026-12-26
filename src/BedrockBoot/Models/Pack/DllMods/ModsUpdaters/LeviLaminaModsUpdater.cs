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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Views.DialogContent.Loader.LeviLamina;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;
// Models.Pack.System 命名空间会遮蔽 System，System.Text.Json 必须走 global:: 显式引用
using Json = global::System.Text.Json;

namespace BedrockBoot.Models.Pack.DllMods.ModsUpdaters;

public class LeviLaminaModsUpdater : IModsUpdater
{
    public IModsManager ModsManager { get; set; }
    public VersionConfig GameInstance { get; set; }

    private LeviModsIndexResponse _leviModsIndexResponse;

    /// <summary>实例已安装的 LeviLamina 本体版本（null = 未装或读取失败，此时无法做兼容过滤）。
    /// 每次检查开始时现读，保证用户中途升级 LL 后锚点不过期。</summary>
    private string? _installedLlVersion;

    /// <summary>最近一次检查的完整结果，供 UI 与更新管线使用。</summary>
    private List<ModUpdateInfo> _results = new();

    public void InitUpdater(VersionConfig gameInstance)
    {
        GameInstance = gameInstance;
    }

    public void UpdateMods()
    {
        Console.WriteLine($"更新 LeviLamina 模组 | Instance: {GameInstance.VersionPath}");

        // 接口是 void 返回，这里 fire-and-forget；内部全量兜底，异常统一落对话框而不是未观察任务
        _ = RunFullCheckAsync();
    }

    private async Task RunFullCheckAsync()
    {
        try
        {
            await UpdateModsInternal();
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"模组更新检查失败: {ex}");
            ShowSimpleDialog(
                I18nManager.Instance["Dialog.ModUpdate.CheckFailed.Title"],
                string.Format(I18nManager.Instance["Dialog.ModUpdate.CheckFailed.Message"], ex.Message));
        }
    }

    /// <summary>检查入口的异步内部实现：立即弹进度框（索引拉取也计入等待）→ 多线程匹配/查更新 → 关框 → 下一步 UI。</summary>
    private async Task UpdateModsInternal()
    {
        if (ModsManager.GetAllMods().Count <= 0)
        {
            ShowSimpleDialog("无可用模组", "当前加载器未安装任何模组，无需更新。");
            return;
        }
        
        // 兼容过滤锚点：现读实例已装的 LL 本体版本（用户中途升级 LL 后也不过期）
        _installedLlVersion = GetInstalledLeviLaminaVersion();

        // 进度对话框先弹：索引拉取可能要几秒，不能让用户干等
        var progressContent = new DialogLeviModCheckProgressContent();
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Dialog.ModUpdate.Check.Title"],
            Content = progressContent,
            SecondaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            SecondaryAction = progressContent.RequestCancel
        });

        var token = progressContent.Token;

        try
        {
            // 索引拉取响应取消：用户点取消时立刻中断等待
            _leviModsIndexResponse = await Task.Run(() => LeviModsSource.GetDataAsync(), token);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"获取 levimc.org 索引失败，无法检查模组更新: {ex.Message}");

            await Dispatcher.UIThread.InvokeAsync(DialogHost.Close);
            ShowSimpleDialog(
                I18nManager.Instance["Dialog.ModUpdate.CheckFailed.Title"],
                I18nManager.Instance["Dialog.ModUpdate.IndexUnreachable"]);
            return;
        }

        // 用户在拉索引期间点了取消
        if (progressContent.IsCancelRequested)
        {
            await Dispatcher.UIThread.InvokeAsync(DialogHost.Close);
            return;
        }

        var results = await CollectResultsWithProgressDialogAsync(progressContent);

        if (results == null) return; // 用户取消了检查，静默结束

        _results = results;

        // 一次性汇总（日志保留排查线索）
        Console.WriteLine("完整匹配的 Mod: " + _results.Count(x => x.State == ModUpdateState.UpToDate || x.State == ModUpdateState.HasUpdate));
        Console.WriteLine("部分匹配的 Mod: " + _results.Count(x => x.State == ModUpdateState.Ambiguous));
        Console.WriteLine("未匹配的 Mod: " + _results.Count(x => x.State == ModUpdateState.NoMatch));

        await Dispatcher.UIThread.InvokeAsync(RunUpdateUiFlowAsync);
    }

    /// <summary>
    ///     带进度对话框的多线程检查：每个模组一个任务（网络详情请求互相独立），
    ///     全部完成后关闭对话框；用户点取消则停止剩余检查并直接关框，返回 null。
    ///     对话框由调用方先弹好（索引拉取阶段就显示），这里复用。
    /// </summary>
    private async Task<List<ModUpdateInfo>?> CollectResultsWithProgressDialogAsync(DialogLeviModCheckProgressContent progressContent)
    {
        List<ModItemInfo> mods;
        try
        {
            mods = ModsManager.GetAllMods();
        }
        catch (Exception ex)
        {
            // ll.mods 目录缺失等：没有可检查的模组，返回空列表走"无更新"提示
            Console.WriteLine($@"读取模组列表失败: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(DialogHost.Close);
            return new List<ModUpdateInfo>();
        }

        // 预读清单，产出可检查项（磁盘 I/O 很快，主线程做即可）
        var pending = new List<(ModUpdateInfo Info, string Folder, ModSourceInfo? Saved)>();
        foreach (var mod in mods)
        {
            var folder = Path.GetDirectoryName(mod.ModPath);
            if (string.IsNullOrEmpty(folder)) continue;

            var manifestFile = Path.Combine(folder, "manifest.json");
            LocalManifest conf;
            try
            {
                conf = new ConfigEntity<LocalManifest>(manifestFile, false).Data;
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"读取清单失败 {manifestFile}: {ex.Message}");
                continue;
            }

            if (conf == null || string.IsNullOrEmpty(conf.Name)) continue;

            ModSourceInfo? saved = null;
            var sourcePath = GetSourceJsonPath(folder);
            if (File.Exists(sourcePath))
            {
                try
                {
                    saved = new ConfigEntity<ModSourceInfo>(sourcePath, false).Data;
                    if (string.IsNullOrEmpty(saved?.Id)) saved = null;
                }
                catch
                {
                    saved = null;
                }
            }

            pending.Add((new ModUpdateInfo(conf, folder), folder, saved));
        }

        if (pending.Count == 0)
        {
            await Dispatcher.UIThread.InvokeAsync(DialogHost.Close);
            return new List<ModUpdateInfo>();
        }

        var results = new List<ModUpdateInfo>();
        var doneCount = 0;
        var gate = new object();
        var token = progressContent.Token;

        progressContent.ReportStatus(I18nManager.Instance["Dialog.ModUpdate.Check.Matching"]);
        progressContent.ReportProgress(0, pending.Count);

        // 多线程检查：每个模组独立任务，详情请求互相独立且 LeviModsSource 自带缓存与节流
        var tasks = pending.Select(item => Task.Run(async () =>
        {
            var (info, folder, saved) = item;
            try
            {
                token.ThrowIfCancellationRequested();

                if (saved != null)
                {
                    // 已绑定来源：按记录检查更新
                    info.Matched = FindEntryById(saved.Id) ?? ToPseudoEntry(saved);
                    await CheckUpdateForMatchedAsync(info);
                }
                else
                {
                    await MatchAndCheckAsync(info, folder);
                }
            }
            catch (OperationCanceledException)
            {
                info.State = ModUpdateState.Error;
                info.ErrorMessage = "已取消";
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"检查模组 {info.LocalName} 更新失败: {ex.Message}");
                info.State = ModUpdateState.Error;
                info.ErrorMessage = ex.Message;
            }
            finally
            {
                lock (gate)
                {
                    results.Add(info);
                    doneCount++;
                }

                if (!token.IsCancellationRequested)
                    progressContent.ReportProgress(doneCount, pending.Count);
            }
        })).ToArray();

        try
        {
            await Task.WhenAll(tasks);
        }
        catch
        {
            // 单任务异常已在内部处理；这里只为等待全部结束
        }

        // 关闭进度对话框；用户取消时对话框自身已标了取消态，这里统一关掉
        await Dispatcher.UIThread.InvokeAsync(DialogHost.Close);

        if (progressContent.IsCancelRequested)
        {
            Console.WriteLine("用户取消了模组更新检查");
            return null;
        }

        return results;
    }

    /// <summary>单模组：匹配来源（唯一命中落盘+拉图标），随后检查更新。</summary>
    private async Task MatchAndCheckAsync(ModUpdateInfo info, string folder)
    {
        var matches = MatchMods(info.LocalName);

        if (matches.Count == 1)
        {
            info.Matched = matches[0];
            await WriteSourceJsonAsync(folder, info.Manifest, matches[0]);
            await CheckUpdateForMatchedAsync(info);

            // 首次绑定来源就拉图标，模组列表立刻有图可显示
            _ = LeviModIconFetcher.FetchAsync(matches[0], folder);
        }
        else if (matches.Count > 1)
        {
            info.State = ModUpdateState.Ambiguous;
            info.Candidates = matches;
        }
        else
        {
            info.State = ModUpdateState.NoMatch;
        }
    }

    // ==== 检查更新 ====

    /// <summary>按已确定的来源取详情，比较本地与远端版本并标记状态。
    /// 远端候选先按「兼容实例已装的 LeviLamina 版本」过滤，避免把低版本游戏实例的模组更到只适配新 LL 的版本。</summary>
    private async Task CheckUpdateForMatchedAsync(ModUpdateInfo info)
    {
        var detail = await LeviModsSource.GetModDetailAsync(info.Matched!.Id);
        if (detail == null)
        {
            info.State = ModUpdateState.Error;
            info.ErrorMessage = "无法获取模组详情";
            return;
        }

        // 只在兼容当前实例的版本里挑最新（按 LL 依赖约束过滤），过滤后为空则报不兼容
        var remoteVersion = PickLatestCompatibleVersion(detail, info, _installedLlVersion);
        if (string.IsNullOrEmpty(remoteVersion))
        {
            info.State = ModUpdateState.Error;
            info.ErrorMessage = I18nManager.Instance["Dialog.ModUpdate.Incompatible"];
            info.IsRemoteIncompatible = true;
            return;
        }

        info.RemoteVersion = remoteVersion;
        info.State = CompareVersions(remoteVersion, info.LocalVersion) > 0
            ? ModUpdateState.HasUpdate
            : ModUpdateState.UpToDate;

        Console.WriteLine(
            $@"检查更新 {info.LocalName}: 本地 {info.LocalVersion} / 远端 {remoteVersion} → {info.State}");
    }

    /// <summary>
    ///     取详情里最新的且兼容当前实例的版本：
    ///     ① 有客户端变体（启动器只装客户端侧）；
    ///     ② 该变体声明的 LeviLamina 依赖约束必须被实例已装的 LL 版本满足。
    ///     LL 版本未知或版本未声明约束时无法判定，放行（保持旧行为）。
    /// </summary>
    private static string? PickLatestCompatibleVersion(LeviModDetail detail, ModUpdateInfo info, string? installedLlVersion)
    {
        var candidates = detail?.Versions?
            .Where(v => !string.IsNullOrEmpty(v.Version) && LeviModsSource.SelectClientVariantLabel(v) != null)
            .ToList();

        if (candidates is not { Count: > 0 })
        {
            // 无客户端变体时退回全量版本表，仍能提示有更新（安装时再决定变体）
            candidates = detail?.Versions?
                .Where(v => !string.IsNullOrEmpty(v.Version))
                .ToList();
        }

        if (candidates is not { Count: > 0 }) return null;

        // 兼容过滤：锚点是实例已装的 LL 版本。LL 未知（未装/读不到）时不过滤——
        // 没装 LL 的实例装模组本来就要先装 LL，此时以加载器安装链的目标为准
        List<LeviModVersion> compatible;
        if (string.IsNullOrEmpty(installedLlVersion))
        {
            compatible = candidates;
        }
        else
        {
            compatible = candidates
                .Where(v => IsVersionCompatibleWithInstalledLl(v, info, installedLlVersion))
                .ToList();

            // 全部不兼容：不推荐任何版本（远端最新是给别的游戏版本用的，装上起不来）
            if (compatible.Count == 0)
            {
                Console.WriteLine(
                    $@"{info.LocalName}: 远端 {candidates.Count} 个版本均与已装 LeviLamina {installedLlVersion} 不兼容，不推荐更新");
                return null;
            }
        }

        string best = compatible[0].Version;
        foreach (var v in compatible.Skip(1))
            if (CompareVersions(v.Version, best) > 0)
                best = v.Version;

        return best;
    }

    /// <summary>校验单个远端版本是否兼容实例已装的 LL：取其客户端变体声明的 LeviLamina 约束做区间匹配。
    /// 未声明 LL 约束的版本无法判定，视为兼容。</summary>
    private static bool IsVersionCompatibleWithInstalledLl(LeviModVersion version, ModUpdateInfo info, string installedLlVersion)
    {
        try
        {
            var label = LeviModsSource.SelectClientVariantLabel(version);
            var asset = LeviModsSource.GetVariantAsset(version, label);
            var llSpec = LeviModsSource.GetLeviLaminaSpec(asset);

            // 没写 LL 依赖的版本（多为远古版本）没有不兼容证据，放行
            if (string.IsNullOrWhiteSpace(llSpec)) return true;

            var ok = LeviVersionSpec.Matches(installedLlVersion, llSpec);
            if (!ok)
                Console.WriteLine(
                    $@"{info.LocalName} {version.Version} 需要 LeviLamina {llSpec}，当前实例为 {installedLlVersion}，跳过");
            return ok;
        }
        catch (Exception ex)
        {
            // 约束解析出错时保守放行，不让单条脏数据阻塞整个检查
            Console.WriteLine($@"校验版本兼容性失败 {info.LocalName} {version.Version}: {ex.Message}");
            return true;
        }
    }

    /// <summary>读实例已装的 LeviLamina 本体版本（与加载器 GetInstalledVersion 同源）。失败返回 null。</summary>
    private string? GetInstalledLeviLaminaVersion()
    {
        try
        {
            var manifestFile = Path.Combine(
                GameInstance.VersionPath!, "config", "BedrockBoot2", "levilamina", "ll.mods",
                "LeviLamina", "manifest.json");

            if (!File.Exists(manifestFile)) return null;

            var conf = new ConfigEntity<LocalManifest>(manifestFile, false).Data;
            return string.IsNullOrEmpty(conf?.Version) ? null : conf.Version;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取已装 LeviLamina 版本失败（跳过兼容过滤）: {ex.Message}");
            return null;
        }
    }

    // ==== source.json ====

    private static string GetSourceJsonPath(string modFolder) =>
        Path.Combine(modFolder, ".bb", "source.json");

    /// <summary>把确定的匹配结果写入模组目录的 .bb/source.json（目录按需创建）。
    /// 安装/更新收尾（LeviModInstallFinalizer）也会调用，localVersionOverride 用于更新后刷新版本记录。</summary>
    internal static async Task WriteSourceJsonAsync(string modFolder, LocalManifest local, LeviModEntry entry, string? localVersionOverride = null)
    {
        var sourcePath = GetSourceJsonPath(modFolder);
        var dir = Path.GetDirectoryName(sourcePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var payload = new ModSourceInfo
        {
            Id = entry.Id ?? string.Empty,
            Name = entry.Name ?? string.Empty,
            LocalName = local.Name ?? string.Empty,
            LocalVersion = localVersionOverride ?? local.Version ?? string.Empty,
            // 索引条目没有版本字段，这里只记录元数据；远端版本以检查更新时的详情接口为准
            Description = entry.Description,
            Url = entry.Url,
            IconUrl = entry.Logo
        };

        // ConfigEntity 只支持整文件原子写；这里内容小，直接序列化即可
        var json = Json.JsonSerializer.Serialize(payload,
            new Json.JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });
        await File.WriteAllTextAsync(sourcePath, json);

        Console.WriteLine($@"已写入来源标记: {sourcePath} → {entry.Id}");
    }

    /// <summary>按 id 在索引里找回条目；索引里没有（远端下架等）时用 source.json 的记录伪造一个壳。</summary>
    private LeviModEntry? FindEntryById(string id)
    {
        var mods = _leviModsIndexResponse?.Mods;
        return mods?.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private static LeviModEntry ToPseudoEntry(ModSourceInfo saved) => new()
    {
        Id = saved.Id,
        Name = saved.Name,
        Description = saved.Description,
        Url = saved.Url,
        Logo = saved.IconUrl
    };

    // ==== 版本比较 ====

    // 与 LeviLamina 加载器 CompareVersions 一致的规则：剥 v 前缀与 -预发布/+构建 后缀，按段数值比较；
    // 数值相同时 stable 视为更新
    private static int CompareVersions(string a, string b)
    {
        var (coreA, preA) = SplitPrerelease(a);
        var (coreB, preB) = SplitPrerelease(b);

        var segA = ParseCoreSegments(coreA);
        var segB = ParseCoreSegments(coreB);

        for (var i = 0; i < Math.Max(segA.Count, segB.Count); i++)
        {
            var x = i < segA.Count ? segA[i] : 0;
            var y = i < segB.Count ? segB[i] : 0;
            if (x != y) return x.CompareTo(y);
        }

        return (preA.Length > 0, preB.Length > 0) switch
        {
            (false, true) => 1,
            (true, false) => -1,
            _ => 0
        };
    }

    private static (string Core, string Pre) SplitPrerelease(string version)
    {
        version = version.Trim().TrimStart('v', 'V');
        var plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        var dash = version.IndexOf('-');
        return dash < 0 ? (version, string.Empty) : (version[..dash], version[(dash + 1)..]);
    }

    private static List<int> ParseCoreSegments(string core)
    {
        var segments = new List<int>();
        foreach (var part in core.Split('.'))
            segments.Add(int.TryParse(part, out var value) ? value : 0);
        return segments;
    }

    // ==== 匹配 ====

    private List<LeviModEntry> MatchMods(string name)
    {
        if (string.IsNullOrEmpty(name) || _leviModsIndexResponse?.Mods == null)
            return new List<LeviModEntry>();

        var mods = _leviModsIndexResponse.Mods;

        var exact = mods
            .Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (exact.Count > 0)
            return exact;

        return mods
            .Where(m =>
                (m.Name?.Contains(name, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (m.Url?.Contains(name, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
    }

    // ==== UI 流程 ====

    /// <summary>
    ///     检查完成后的 UI 流：先处理多匹配项（有才弹选择框），
    ///     选完对选中的项补一次更新检查；随后弹出确认对话框（有可更新项才弹）。
    /// </summary>
    private async Task RunUpdateUiFlowAsync()
    {
        // 1) 多匹配项批量选择：无 Ambiguous 就跳过，不打扰用户
        var ambiguous = _results.Where(x => x.State == ModUpdateState.Ambiguous).ToList();
        if (ambiguous.Count > 0)
        {
            var chooser = new DialogChooseLeviModMatchContent(ambiguous);
            DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["Dialog.ModUpdate.ChooseMatch.Title"],
                Content = chooser,
                CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
                AccountButton = DialogButtons.CloseButton,
                CloseAction = async () => await OnMatchesChosenAsync(chooser)
            });
            return;
        }

        // 2) 无需选择：直接进确认环节
        ShowConfirmDialog();
    }

    private async Task OnMatchesChosenAsync(DialogChooseLeviModMatchContent chooser)
    {
        var selections = chooser.GetSelections();
        if (selections.Count == 0)
        {
            ShowConfirmDialog();
            return;
        }

        // 选完的项也要查更新：同样走进度对话框 + 多线程
        var progressContent = new DialogLeviModCheckProgressContent();
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Dialog.ModUpdate.Check.Title"],
            Content = progressContent,
            AccountButton = DialogButtons.CloseButton
        });

        progressContent.ReportProgress(0, selections.Count);

        var gate = new object();
        var doneCount = 0;

        var tasks = selections.Select(pair => Task.Run(async () =>
        {
            var (info, entry) = pair;
            info.Matched = entry;
            info.Candidates = null;
            try
            {
                await WriteSourceJsonAsync(info.ModFolder, info.Manifest, entry);
                await CheckUpdateForMatchedAsync(info);
                _ = LeviModIconFetcher.FetchAsync(entry, info.ModFolder);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"处理匹配选择失败 {info.LocalName}: {ex.Message}");
                info.State = ModUpdateState.Error;
                info.ErrorMessage = ex.Message;
            }
            finally
            {
                lock (gate) doneCount++;
                progressContent.ReportProgress(doneCount, selections.Count);
            }
        })).ToArray();

        try
        {
            await Task.WhenAll(tasks);
        }
        catch
        {
            // 单任务异常已在内部处理
        }

        await Dispatcher.UIThread.InvokeAsync(DialogHost.Close);

        // 继续确认环节
        ShowConfirmDialog();
    }

    /// <summary>弹出"确认更新"对话框；没有任何可更新项时改为提示一条通知。
    /// 存在与当前实例不兼容的远端版本时，提示文案说明原因，避免"为什么没得更"的疑惑。</summary>
    private void ShowConfirmDialog()
    {
        var updatable = _results.Where(x => x.HasNewerRemote).ToList();
        if (updatable.Count == 0)
        {
            var incompatibleCount = _results.Count(x => x.IsRemoteIncompatible);
            ShowSimpleDialog(
                I18nManager.Instance["Dialog.ModUpdate.None.Title"],
                incompatibleCount > 0
                    ? string.Format(I18nManager.Instance["Dialog.ModUpdate.None.Incompatible"], incompatibleCount)
                    : I18nManager.Instance["Dialog.ModUpdate.None.Message"]);
            return;
        }

        var confirm = new DialogConfirmLeviModUpdateContent(updatable, OnUpdateConfirmed);
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Dialog.ModUpdate.Confirm.Title"],
            Content = confirm,
            CloseButtonText = I18nManager.Instance["Dialog.ModUpdate.Confirm.Update"],
            PrimaryButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () => confirm.CommitSelections()
        });
    }

    private void OnUpdateConfirmed(List<ModUpdateInfo> confirmed)
    {
        Console.WriteLine($@"用户确认更新 {confirmed.Count} 个模组，加入任务列表并行执行");

        // 多线程并行更新走任务列表：每个模组独立 LipClient 管线，图标随装随拉
        var taskItem = new global::BedrockBoot.Views.TaskItem.TaskUpdateLeviModsItem(GameInstance, confirmed);
        var tuid = Models.Global.GlobalModel.TaskManager.AddTask(taskItem);

        taskItem.Install(succeeded =>
        {
            Models.Global.GlobalModel.TaskManager.RemoveTask(tuid, succeeded);
            ModsManager.OnRefresh?.Invoke();
        });
    }

    private void ShowSimpleDialog(string title, string message)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = title,
            Content = message,
            CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"],
            AccountButton = DialogButtons.CloseButton
        });
    }
}
