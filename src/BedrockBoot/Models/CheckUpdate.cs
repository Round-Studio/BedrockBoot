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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Models.Account.Github;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Enum.Config;
using Octokit;
using GlobalModel = BedrockBoot.Core.Global.GlobalModel;

namespace BedrockBoot.Models;

public enum UpdateSource
{
    Release,
    Action
}

public class UpdateCheckResult
{
    public UpdateSource Source { get; init; }
    public Release? Release { get; init; }
    public WorkflowRun? WorkflowRun { get; init; }

    /// <summary>
    ///     API 不可用时从 <c>version</c> 分支读到的版本号（带 v，与 Release Tag 同形）。
    /// 此时 <see cref="Release" /> 为 null，但下载、展示都不需要它。
    /// </summary>
    public string? FallbackTag { get; init; }

    /// <summary>API 不可用时从 <c>version</c> 分支读到的更新日志（Markdown）</summary>
    public string? FallbackBody { get; init; }

    /// <summary>API 不可用时的资产直链：不依赖 Release 对象也能下到同一个构建</summary>
    public string? DirectDownloadUrl { get; init; }

    public string DisplayName => Source == UpdateSource.Release
        ? Release?.TagName ?? FallbackTag ?? ""
        : $"{WorkflowRun?.Name} #{WorkflowRun?.RunNumber}";

    public string CommitSha => Source == UpdateSource.Release
        ? Release?.TargetCommitish ?? ""
        : WorkflowRun?.HeadSha ?? "";
}

public class CheckUpdate
{
    private const string Owner = "Round-Studio";
    private const string Repo = "BedrockBoot";

    /// <summary>
    ///     API 检查的时限。Octokit 默认超时过长，api.github.com 无声卡住时用户要干等；
    ///     超时抛 TimeoutException，正式版/预览版会进 version 分支的回退流程。
    ///     所有分页请求共享同一个时限。
    /// </summary>
    private static readonly TimeSpan ApiCheckTimeout = TimeSpan.FromSeconds(30);

    private static async Task<T> WithTimeout<T>(Func<GitHubClient, CancellationToken, Task<T>> query, string what)
    {
        using var timeout = new CancellationTokenSource(ApiCheckTimeout);
        var token = timeout.Token;
        try
        {
            return await GitHubApiClient.ExecuteAsync(client =>
            {
                token.ThrowIfCancellationRequested();
                return query(client, token);
            }).WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new TimeoutException($@"{what}超过 {ApiCheckTimeout.TotalSeconds} 秒未响应");
        }
    }

    private static async Task<Release?> FindLatestReleaseAsync(GitHubClient client, bool preview,
        CancellationToken token)
    {
        for (var page = 1; ; page++)
        {
            token.ThrowIfCancellationRequested();
            var releases = await client.Repository.Release.GetAll(Owner, Repo,
                new ApiOptions { StartPage = page, PageSize = 100, PageCount = 1 }).ConfigureAwait(false);
            var match = releases.FirstOrDefault(release => release.Prerelease == preview);
            if (match != null || client.GetLastApiInfo()?.Links.ContainsKey("next") != true)
                return match;
        }
    }

    public static async Task<Release?> Update()
    {
        var preview = GlobalModel.Config.Data.UpdateType == UpdateType.Preview;
        var latest = await WithTimeout((client, token) => FindLatestReleaseAsync(client, preview, token), @"Release 检查");
        Console.WriteLine($@"预览版：{preview}");

        if (latest == null)
        {
            Console.WriteLine(@"未找到匹配的 Release，跳过更新检查。");
            return null;
        }

        Console.WriteLine($@"最新版本: {latest.TagName}");

        if (!IsCurrentVersion(latest.TagName))
            return latest;

        Console.WriteLine($@"当前为最新版本 {latest.TagName}，无需启动更新。");

        return null;
    }

    /// <summary>
    ///     远端 Tag 是否就是当前运行的版本。CI 生成的版本号会省略前导 0
    ///     （<c>v2.1.11.0308</c> 与 <c>2.1.11.308</c>），逐段按数字比较；
    ///     Tag 段数比程序集版本少时按尾部对齐（例如 <c>v2.1.11</c> 对 <c>2.1.11.0</c>）。
    ///     <para>
    ///     不能像以前那样整体去掉字符 <c>0</c> 再 EndsWith：<c>102</c> 与 <c>120</c>
    ///     都会被削成 <c>12</c>，把「落后一个构建」误判成「已是最新」。
    ///     </para>
    /// </summary>
    private static bool IsCurrentVersion(string? tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName)) return false;

        var current = SplitVersion(Assembly.GetExecutingAssembly().GetName().Version!.ToString());
        var remote = SplitVersion(tagName);
        if (remote.Length == 0 || remote.Length > current.Length) return false;

        return current[(current.Length - remote.Length)..].SequenceEqual(remote);
    }

    /// <summary>把 <c>v2.1.11.0308</c> 拆成去前导 0 的段；非数字段原样保留</summary>
    private static string[] SplitVersion(string version) =>
        version.Trim().TrimStart('v', 'V')
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => int.TryParse(part.Trim(), out var number) ? number.ToString() : part.Trim())
            .ToArray();

    /// <summary>
    ///     API 不可用时的兜底：从仓库 <c>version</c> 分支读版本号与更新日志
    ///     （<c>info/release</c> / <c>info/preview</c>、<c>changelog/&lt;版本号&gt;.md</c>）。
    ///     <para>
    ///     <c>Available = false</c> 表示这个通道也读不到，调用方应继续抛错；
    ///     <c>Available = true</c> 且 <c>Result = null</c> 表示已经是最新版本。
    ///     </para>
    /// </summary>
    private static async Task<(bool Available, UpdateCheckResult? Result)> TryGetFallbackAsync(
        UpdateType updateType)
    {
        var version = await LauncherReleaseSource.TryGetVersionAsync(updateType);
        if (version == null)
        {
            Console.WriteLine(@"启动器版本号兜底通道也不可用");
            return (false, null);
        }

        var tag = LauncherReleaseSource.ToTag(version);
        if (IsCurrentVersion(tag))
        {
            Console.WriteLine($@"当前为最新版本 {tag}（兜底通道），无需启动更新。");
            return (true, null);
        }

        var body = await LauncherReleaseSource.TryGetChangelogAsync(version);
        return (true, new UpdateCheckResult
        {
            Source = UpdateSource.Release,
            FallbackTag = tag,
            FallbackBody = body,
            // 只在支持自更新的平台上给直链，避免在其它平台把 Windows 产物当成更新包
            DirectDownloadUrl = LauncherDirectDownloadHelper.IsSupported
                ? LauncherReleaseSource.GetDownloadUrl(version)
                : null
        });
    }

    private static async Task<WorkflowRun?> FindLatestActionRunAsync(GitHubClient client,
        CancellationToken token)
    {
        if (LauncherUpdatePackage.ArtifactName == null) return null;

        for (var page = 1; ; page++)
        {
            token.ThrowIfCancellationRequested();
            // 只检查 Commit 通道的构建，避免把其它成功的工作流当成可安装更新。
            var runs = await client.Actions.Workflows.Runs.ListByWorkflow(Owner, Repo, "develop_push.yml",
                new WorkflowRunsRequest { Status = CheckRunStatusFilter.Success },
                new ApiOptions { StartPage = page, PageSize = 20, PageCount = 1 }).ConfigureAwait(false);
            var hasNext = client.GetLastApiInfo()?.Links.ContainsKey("next") == true;

            foreach (var run in runs.WorkflowRuns)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    // 公开仓库的产物元数据允许匿名读取，只有下载才需要登录。
                    var artifacts = await client.Actions.Artifacts.ListWorkflowArtifacts(Owner, Repo, run.Id)
                        .ConfigureAwait(false);
                    if (artifacts.Artifacts.Any(artifact => LauncherUpdatePackage.MatchesArtifact(
                            artifact.Name, artifact.Expired, LauncherUpdatePackage.CurrentPlatform,
                            RuntimeInformation.ProcessArchitecture)))
                        return run;
                }
                catch (ApiException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized
                                                  or System.Net.HttpStatusCode.Forbidden)
                {
                    // 元数据受权限限制时仍保留匿名版本检查；下载阶段再提示登录或权限问题。
                    return run;
                }
            }

            if (!hasNext) return null;
        }
    }

    public static async Task<WorkflowRun?> GetLatestActionRunAsync()
    {
        var latest = await WithTimeout(FindLatestActionRunAsync, @"Commit 检查");

        if (latest == null)
        {
            Console.WriteLine(@"未找到成功的 Action 运行记录。");
            return null;
        }

        Console.WriteLine($@"最新 Action: {latest.Name} #{latest.RunNumber}");
        Console.WriteLine($@"提交: {latest.HeadSha}");
        Console.WriteLine($@"时间: {latest.CreatedAt}");

        return latest;
    }

    public static async Task<UpdateCheckResult?> CheckAsync()
    {
        if (GlobalModel.Config.Data.UpdateType == UpdateType.Commit)
        {
            // 公开仓库的 Actions 接口允许匿名读取，未登录也能拿到最新提交与更新日志；
            // 只有下载产物需要登录并授予 repo 权限，那一步会自己提示
            var run = await GetLatestActionRunAsync();
            if (run == null)
                return null;

            // ① 让运行中的二进制自证身份：CI 用 /p:Version=... 构建，.NET SDK 会自动把
            // git 提交 SHA 追加在 InformationalVersion 的 '+' 之后（如 v2026.11.29.0805+81ef18...）。
            var runningSha = GetRunningCommitSha();
            var appliedSha = GetAppliedCommitSha();

            if (!string.IsNullOrEmpty(runningSha))
            {
                // 记录与实际运行的二进制不一致 = 二进制被手动替换过（降级、换包、更新进程失败回滚）。
                // 以二进制为准覆盖记录，保证 last_commit.sha 始终等于"最后实际运行的提交"，
                // 旧记录从此不会把任何版本的运行结果蒙蔽成"已是最新"
                if (!string.Equals(appliedSha, runningSha, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine(
                        $@"last_commit.sha({appliedSha ?? "空"}) 与运行中二进制({runningSha}) 不一致，以二进制为准覆盖");
                    RecordAppliedCommitSha(runningSha);
                }

                if (run.HeadSha.StartsWith(runningSha, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($@"当前运行的启动器已是最新提交 {run.HeadSha}，无需更新。");
                    return null;
                }
            }
            else if (!string.IsNullOrEmpty(appliedSha) &&
                     run.HeadSha.StartsWith(appliedSha, StringComparison.OrdinalIgnoreCase))
            {
                // 兜底：二进制里没有 SHA 后缀（如在 git 仓库外构建）才依赖更新成功后写入的记录
                Console.WriteLine($@"当前已是最新提交 {run.HeadSha}，无需更新。");
                return null;
            }

            return new UpdateCheckResult
            {
                Source = UpdateSource.Action,
                WorkflowRun = run
            };
        }

        return await CheckReleaseAsync();
    }

    /// <summary>
    ///     正式版/预览版的检查入口：GitHub API 优先，API 不可用时退回 version 分支的
    ///     版本号 + 更新日志（普通网页请求，不消耗 API 配额）。
    ///     <para>
    ///     两条通道都拿不到 version 分支文件时，把 API 的异常继续抛给调用方——
    ///     由界面弹网络错误并提供“强制下载最新版”，而不是误报“已是最新”。
    ///     </para>
    /// </summary>
    private static async Task<UpdateCheckResult?> CheckReleaseAsync()
    {
        var updateType = GlobalModel.Config.Data.UpdateType;

        try
        {
            var release = await Update();
            return release == null
                ? null
                : new UpdateCheckResult { Source = UpdateSource.Release, Release = release };
        }
        catch (Exception ex) when (updateType is UpdateType.Release or UpdateType.Preview)
        {
            Console.WriteLine($@"GitHub API 检查更新失败：{ex.Message}；改从 version 分支读取版本信息");

            var (available, result) = await TryGetFallbackAsync(updateType);
            if (!available)
            {
                Console.WriteLine(@"version 分支同样不可用，按更新检查失败处理");
                throw;
            }

            return result;
        }
    }

    private static string CommitRecordPath =>
        Path.Combine(PathsList.ConfigFolderPath, "update", "last_commit.sha");

    /// <summary>
    ///     当前运行的启动器对应的提交 SHA。CI 用 <c>/p:Version=日期版本</c> 构建，
    ///     .NET SDK 会把 git 提交 SHA 自动追加在 InformationalVersion 的 <c>+</c> 之后；
    ///     本地 Debug 构建同样携带（形如 <c>1.0.0+9dd6c774...</c>）。
    ///     在 git 仓库外构建（无 SourceRevisionId）时返回 null。
    /// </summary>
    public static string? GetRunningCommitSha()
    {
        try
        {
            var informational = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrEmpty(informational)) return null;

            var plus = informational.LastIndexOf('+');
            if (plus < 0 || plus == informational.Length - 1) return null;

            var sha = informational[(plus + 1)..].Trim();
            return sha.Length is >= 7 and <= 40 && sha.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')
                ? sha
                : null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取当前二进制的提交 SHA 失败: {ex.Message}");
            return null;
        }
    }

    public static string? GetAppliedCommitSha()
    {
        try
        {
            return File.Exists(CommitRecordPath)
                ? File.ReadAllText(CommitRecordPath).Trim()
                : null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"读取已应用提交记录失败: {ex.Message}");
            return null;
        }
    }

    public static void RecordAppliedCommitSha(string sha)
    {
        try
        {
            var directory = Path.GetDirectoryName(CommitRecordPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(CommitRecordPath, sha);
            Console.WriteLine($@"已记录应用的提交: {sha}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"记录已应用提交失败: {ex.Message}");
        }
    }

    public static UpdateType GetBodyUpdateType()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version!.ToString();
        //if (IsStrictDateVersion(version))
        if (IsPreviewVersion(version))
            return UpdateType.Preview;

#if DEBUG
        return UpdateType.Debug;
#else
        return UpdateType.Release;
#endif
    }

    private static bool IsPreviewVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;

        version = version.Trim().TrimStart('v', 'V');
        var first = version.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first is { Length: 4 } && first.All(char.IsDigit);
    }

    private static bool IsStrictDateVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return false;

        version = version.TrimStart('v', 'V');

        var pattern = @"^(20\d{2})\.(0?[1-9]|1[0-2])\.(0?[1-9]|[12]\d|3[01])\.(\d{1,6})$";

        if (!Regex.IsMatch(version, pattern))
            return false;

        var parts = version.Split('.');
        var timePart = parts[3];

        if (!int.TryParse(timePart, out var time))
            return false;

        if (timePart.Length == 1 || timePart.Length == 2)
            return time <= 23;

        if (timePart.Length == 3 || timePart.Length == 4)
        {
            var hour = time / 100;
            var minute = time % 100;
            return hour <= 23 && minute <= 59;
        }

        if (timePart.Length >= 5)
        {
            var hour = time / 10000;
            var minute = time / 100 % 100;
            var second = time % 100;
            return hour <= 23 && minute <= 59 && second <= 59;
        }

        return true;
    }
}
