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
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BedrockBoot.Service.Protocol.Routes;
using BedrockBoot.Service.Protocol.Schemes;

namespace BedrockBoot.Service.Protocol;

/// <summary>
///     URL 协议宿主：所有协议头（bedrockboot://、levilauncher:// 等）共用的
///     单实例管理、IPC 转发、URL 解析与路由分发入口。
///     协议头的注册表注册已拆分到 <see cref="UrlSchemeRegistry"/>（按 <see cref="IUrlScheme"/> 清单驱动）；
///     路由由 <see cref="ProtocolRoutes.RegisterAll"/> 集中注册，所有协议头共享同一张路由表：
///     - {scheme}://about?from=home                          跳转关于页
///     - {scheme}://install/github.com/LiteLDev/Arke?version=0.1.9   安装 LeviLamina 模组
/// </summary>
public static class BedrockbootUrlProtocol
{
    /// <summary>
    ///     协议头清单：每个协议头一份 <see cref="IUrlScheme"/>，独立注册、独立开关
    /// </summary>
    public static readonly IUrlScheme[] Schemes =
    {
        new BedrockbootScheme(),
        new LeviLauncherScheme()
    };

    /// <summary>
    ///     主协议头名，仅用于日志展示；实际解析按 <see cref="Schemes"/> 逐一匹配
    /// </summary>
    public const string Scheme = "bedrockboot";

    /// <summary>
    ///     命名管道名称：与 exe 名称无关，改名前缀的多个进程共用同一条管道
    /// </summary>
    private const string PipeName = @"RoundStudio.BedrockBoot.UrlProtocol";
    private const string ActivateWindowCommand = "activate-window";
    private static readonly TaskCompletionSource MainWindowReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
#endif

    /// <summary>
    ///     单例互斥体名称：同样与 exe 名称无关。
    ///     使用 Local\ 前缀保证按 Windows 会话隔离，配合当前用户限定管道，避免跨会话/跨用户串扰。
    /// </summary>
    private const string MutexNameWindows = @"Local\RoundStudio.BedrockBoot.UrlProtocol";
    private const string MutexNameUnix = @"RoundStudio.BedrockBoot.UrlProtocol";

    /// <summary>
    ///     转发协议请求到已运行实例的总预算时间
    /// </summary>
    private static readonly TimeSpan ForwardDeadline = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     单次尝试连接管道的最长等待时间
    /// </summary>
    private static readonly TimeSpan ConnectAttemptTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>
    ///     服务端等待单个请求的最长时间（防止异常客户端长时间占用唯一管道实例）
    /// </summary>
    private static readonly TimeSpan IpcReadTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     单条协议请求的最大长度，防止内存被异常数据撑爆
    /// </summary>
    private const int MaxPayloadLength = 64 * 1024;

    private static readonly CancellationTokenSource IpcShutdown = new();

    /// <summary>
    ///     持有对互斥体的引用，保证整个进程生命周期内不被回收、不被释放
    /// </summary>
    private static Mutex _instanceMutex;

    /// <summary>
    ///     本实例启动时携带的协议请求（若本实例是唯一实例则暂存，待 UI 就绪后执行）
    /// </summary>
    private static ProtocolRequest _pendingRequest;

    /// <summary>
    ///     取走并清空暂存的协议请求
    /// </summary>
    public static ProtocolRequest? TakePendingRequest()
    {
        var request = _pendingRequest;
        _pendingRequest = null;
        return request;
    }

    /// <summary>
    ///     启动阶段调用：保证只唤醒一个进程实例，并处理协议唤醒。
    /// </summary>
    /// <param name="args">进程命令行参数</param>
    /// <returns>true 表示本进程应立即退出；false 表示继续正常启动</returns>
    public static bool WakeUp(IReadOnlyList<string> args)
    {
        if (HasSpecialMode(args))
        {
            Console.WriteLine(@"更新/提权/文件导入/快捷启动模式，跳过单实例限制");
            return false;
        }

        var payload = ExtractProtocolPayload(args);

        // 每次启动按各协议头清单自修复注册：启用则重写指向当前 exe（避免改名/更新后失效），
        // 关闭则卸载残留注册（此前启用过、配置已关）。各协议头开关独立。
        foreach (var scheme in Schemes)
        {
            if (scheme.IsEnabled)
                UrlSchemeRegistry.Register(scheme);
            else
                UrlSchemeRegistry.Unregister(scheme);
        }

        if (!TryAcquireFirstInstance())
        {
            Console.WriteLine(@"检测到已有 BedrockBoot 实例在运行");
            if (string.IsNullOrEmpty(payload))
            {
                var activated = TryForwardAsync(ActivateWindowCommand).GetAwaiter().GetResult();
                Console.WriteLine(activated ? @"已请求激活主窗口，本进程退出" : @"唤醒主窗口失败，本进程退出");
                return true;
            }

            var forwarded = TryForwardAsync(payload).GetAwaiter().GetResult();
            Console.WriteLine(forwarded
                ? @"协议请求已转发至运行中的实例，本进程退出"
                : @"转发协议请求失败，本进程退出");
            return true;
        }

        Console.WriteLine(@"本进程作为唯一 BedrockBoot 实例继续运行");

        // 成为唯一实例后立刻启动 IPC 服务，缩小协议唤醒的竞争窗口
        _ = ListenAsync(IpcShutdown.Token);

        ProtocolRoutes.RegisterAll();

        if (!string.IsNullOrEmpty(payload))
        {
            var request = Parse(payload);
            if (request == null)
            {
                Console.WriteLine($@"无法解析协议 URL: {payload}");
            }
            else
            {
                _pendingRequest = request;
                Console.WriteLine($@"暂存协议请求，待界面就绪后执行: {payload}");
            }
        }

        return false;
    }

    /// <summary>
    ///     解析协议 URL（接受清单内任意协议头：bedrockboot://、levilauncher:// 等）
    /// </summary>
    /// <param name="url">原始协议 URL，如 bedrockboot://about?from=home</param>
    /// <returns>解析出的协议请求；不属于任何已清单协议头时返回 null</returns>
    public static ProtocolRequest? Parse(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        var text = url.Trim();
        var rest = ExtractRemainderAfterScheme(text, out var scheme);
        if (rest == null)
            return null;

        // 去掉 fragment，浏览器可能追加 #hash
        var fragmentIndex = rest.IndexOf('#');
        if (fragmentIndex >= 0)
            rest = rest[..fragmentIndex];

        // 分离 path 与 query
        var queryIndex = rest.IndexOf('?');
        var path = queryIndex >= 0 ? rest[..queryIndex] : rest;
        var queryText = queryIndex >= 0 ? rest[(queryIndex + 1)..] : "";

        var pathParts = path.Trim('/').Split('/');
        var route = pathParts.Length > 0 && pathParts[0].Length > 0 ? pathParts[0] : "";

        var segments = new List<string>();
        for (var i = 1; i < pathParts.Length; i++)
            if (pathParts[i].Length > 0)
                segments.Add(Uri.UnescapeDataString(pathParts[i]));

        return new ProtocolRequest
        {
            Raw = url,
            Scheme = scheme,
            Route = route,
            Segments = segments.ToArray(),
            Query = ParseQueryString(queryText)
        };
    }

    /// <summary>
    ///     执行协议请求（会切换到 UI 线程执行路由）
    /// </summary>
    public static void Dispatch(ProtocolRequest request)
    {
        if (string.IsNullOrEmpty(request.Route))
        {
            Console.WriteLine(@"协议请求未携带路由");
            return;
        }

        var route = ProtocolRouteRegistry.Instance.Get(request.Route);
        if (route == null)
        {
            Console.WriteLine($@"未注册的路由: {request.Scheme}://{request.Route}");
            Console.WriteLine($@"已注册的路由: {string.Join(", ", ProtocolRouteRegistry.Instance.GetRegisteredRouteNames())}");
            return;
        }

        var target = request.Segments.Length > 0 ? string.Join("/", request.Segments) : "";
        Console.WriteLine($@"执行协议路由: {request.Scheme}://{request.Route}/{(target.Length > 0 ? target : "")}");
        Dispatcher.UIThread.Post(() =>
        {
            FlashMainWindow();
            _ = route.ExecuteAsync(request.Segments, request.Query);
        });
    }

    /// <summary>
    ///     将主窗口短暂置顶后立刻取消，一瞬间覆盖当前前台窗口，
    ///     提示用户协议请求已被启动器接收。
    /// </summary>
    private static void FlashMainWindow()
    {
        try
        {
            var window = Models.Global.GlobalModel.MainWindow;
            if (window == null)
                return;

            // 先激活确保窗口获得前台身份，再短暂置顶压过当前前台窗口，随后还原
            window.Activate();
            window.Topmost = true;
            window.Topmost = false;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"协议唤醒置顶主窗口失败（不影响路由执行）: {ex.Message}");
        }
    }

    /// <summary>
    ///     执行暂存的协议请求（UI 就绪后调用）
    /// </summary>
    public static void ExecutePendingRequest()
    {
        MainWindowReady.TrySetResult();
        var request = TakePendingRequest();
        if (request == null)
            return;

        Console.WriteLine($@"执行暂存的协议请求: {request.Raw}");
        Dispatch(request);
    }

    /// <summary>
    ///     过滤掉协议相关参数，避免干扰 Avalonia 等后续参数解析
    /// </summary>
    public static IReadOnlyList<string> FilterStartupArgs(IReadOnlyList<string> args)
    {
        var result = new List<string>(args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];

            // 各协议头的命令行开关（含遗留兼容开关）与其后紧跟的协议 URL
            if (IsAnySchemeSwitch(arg))
            {
                i++;
                continue;
            }

            // 裸协议 URL 参数（无开关前缀直接传入）
            if (StartsWithAnyScheme(arg))
                continue;

            result.Add(arg);
        }

        return result;
    }

    /// <summary>
    ///     判断参数是否为任意清单内协议头的命令行开关（含遗留兼容开关）
    /// </summary>
    private static bool IsAnySchemeSwitch(string arg)
    {
        foreach (var scheme in Schemes)
        {
            if (string.Equals(arg, scheme.CliSwitch, StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (var legacy in scheme.LegacyCliSwitches)
                if (string.Equals(arg, legacy, StringComparison.OrdinalIgnoreCase))
                    return true;
        }

        return false;
    }

    /// <summary>
    ///     判断参数是否以任意清单内协议头开头（裸 URL 形态）
    /// </summary>
    private static bool StartsWithAnyScheme(string arg)
    {
        foreach (var scheme in Schemes)
            if (arg.StartsWith(scheme.Scheme + ":", StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    /// <summary>
    ///     提取命令行中的协议 URL 载荷：匹配任意清单内协议头的开关及其后紧跟的 URL
    /// </summary>
    private static string? ExtractProtocolPayload(IReadOnlyList<string> args)
    {
        for (var i = 0; i + 1 < args.Count; i++)
            if (IsAnySchemeSwitch(args[i]))
                return args[i + 1];

        return null;
    }

    /// <summary>
    ///     剥离 URL 的协议头部分，返回剩余内容与识别到的协议头名。
    ///     按清单逐一匹配所有协议头（如 bedrockboot://、levilauncher://）。
    /// </summary>
    private static string? ExtractRemainderAfterScheme(string text, out string scheme)
    {
        scheme = string.Empty;

        foreach (var candidate in Schemes)
        {
            var prefix = candidate.Scheme + "://";
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                scheme = candidate.Scheme;
                return text[prefix.Length..];
            }

            if (text.StartsWith(candidate.Scheme + ":", StringComparison.OrdinalIgnoreCase))
            {
                scheme = candidate.Scheme;
                return text[(candidate.Scheme.Length + 1)..];
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string> ParseQueryString(string query)
    {
        var result = new Dictionary<string, string>();
        if (string.IsNullOrEmpty(query))
            return result;

        foreach (var pair in query.Split('&'))
        {
            if (string.IsNullOrEmpty(pair))
                continue;

            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]);
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";
            result[key] = value;
        }

        return result;
    }

    private static bool HasSpecialMode(IReadOnlyList<string> args)
    {
        var specialModes = new[]
        {
            "-update", "-updatev2", "--update-launcher", "--update-replace",
            "-runas", "-jump", "-open", "-xuser-host"
        };

        return args.Any(arg => specialModes.Contains(arg, StringComparer.OrdinalIgnoreCase));
    }

    private static bool TryAcquireFirstInstance()
    {
        try
        {
            var mutexName = OperatingSystem.IsWindows() ? MutexNameWindows : MutexNameUnix;
            _instanceMutex = new Mutex(true, mutexName, out var createdNew);

            if (createdNew)
                return true;

            try
            {
                return _instanceMutex.WaitOne(TimeSpan.Zero);
            }
            catch (AbandonedMutexException)
            {
                // 上一实例异常退出，未正确释放互斥体，本进程接管
                return true;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"创建单实例互斥体失败，继续启动: {ex.Message}");
            return true;
        }
    }

    private static async Task ListenAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine($@"BedrockBoot 协议 IPC 服务已启动 (pipe: {PipeName})");

        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                // CurrentUserOnly 仅 Windows 支持，跨平台重构后须按平台分支，避免 Linux 上构造直接抛异常。
                // maxInstances 取 2：处理上一请求的实例仍存活时，循环要能立刻创建下一个实例等新连接；
                // 取 1 会抛"所有的管道范例都在使用中"。
#if WINDOWS
                server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    2,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
#else
                server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    2,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
#endif
            }
            catch (Exception ex)
            {
                // 创建失败（如上一请求尚未释放实例）只代表本轮暂时无空闲实例，
                // 绝不能退出：否则 IPC 服务永久死亡，之后所有协议激活全部静默失败
                Console.WriteLine($@"创建协议 IPC 管道失败，稍后重试: {ex.Message}");
                try
                {
                    await Task.Delay(300, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            try
            {
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch (IOException ex)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                Console.WriteLine($@"等待协议连接失败: {ex.Message}");
                await Task.Delay(200, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var connection = server;
            _ = Task.Run(async () =>
            {
                try
                {
                    await HandleClientAsync(connection).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"处理协议请求失败: {ex.Message}");
                }
            }, cancellationToken);
        }
    }

    private static async Task HandleClientAsync(NamedPipeServerStream server)
    {
        using (server)
        {
            var payload = await ReadLineBytesAsync(server, IpcReadTimeout).ConfigureAwait(false);

            if (payload == ActivateWindowCommand)
            {
                // 管道先于 Avalonia 启动。等主窗口就绪并执行激活后再回复第二个进程。
                await MainWindowReady.Task.WaitAsync(ForwardDeadline).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(Models.CoreInitialize.ShowMainWindow);
            }
            else if (!string.IsNullOrWhiteSpace(payload))
            {
                Console.WriteLine($@"收到 BedrockBoot 协议请求: {payload}");

                var request = Parse(payload);
                if (request == null)
                    Console.WriteLine($@"无法解析协议 URL: {payload}");
                else
                    Dispatch(request);
            }

            var ack = Encoding.UTF8.GetBytes("ok\n");
            await server.WriteAsync(ack, IpcShutdown.Token).ConfigureAwait(false);
            await server.FlushAsync(IpcShutdown.Token).ConfigureAwait(false);
        }
    }

    private static async Task<bool> TryForwardAsync(string payload)
    {
        var deadline = DateTime.UtcNow + ForwardDeadline;

        while (true)
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

            try
            {
                using (var connectCts = new CancellationTokenSource(ConnectAttemptTimeout))
                {
                    await client.ConnectAsync(connectCts.Token).ConfigureAwait(false);
                }

#if WINDOWS
                // 将本次用户启动获得的前台权限交给已连接的主实例。
                if (payload == ActivateWindowCommand && GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid))
                    AllowSetForegroundWindow(pid);
#endif
                var data = Encoding.UTF8.GetBytes(payload + "\n");
                await client.WriteAsync(data, CancellationToken.None).ConfigureAwait(false);
                await client.FlushAsync(CancellationToken.None).ConfigureAwait(false);

                var ack = await ReadLineBytesAsync(client, ForwardDeadline).ConfigureAwait(false);
                return ack == "ok";
            }
            catch (OperationCanceledException)
            {
                // 主实例可能仍在启动中，稍后重试；预算耗尽时由下方 deadline 检查统一返回失败
            }
            catch (IOException)
            {
            }

            if (DateTime.UtcNow >= deadline)
                return false;

            await Task.Delay(150).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     从管道读取一行文本（以 \n 结尾）。
    ///     注意：不能在读取之前向同一管道创建 StreamWriter，否则会造成读取死锁，
    ///     因此这里统一使用底层字节读写，规避该问题。
    /// </summary>
    private static async Task<string?> ReadLineBytesAsync(PipeStream stream, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[8192];
        var text = new StringBuilder();

        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cts.Token).ConfigureAwait(false);
            if (read <= 0)
                break;

            text.Append(Encoding.UTF8.GetString(buffer, 0, read));

            var current = text.ToString();
            var newlineIndex = current.IndexOf('\n');
            if (newlineIndex >= 0)
                return current[..newlineIndex].TrimEnd('\r');

            if (text.Length > MaxPayloadLength)
                return null;
        }

        return text.Length > 0 ? text.ToString().TrimEnd('\r') : null;
    }
}

/// <summary>
///     解析后的协议请求：来源协议头 + 路由 + 路径段 + 查询参数
/// </summary>
public sealed class ProtocolRequest
{
    public required string Raw { get; init; }

    /// <summary>识别到的来源协议头名（如 "bedrockboot"、"levilauncher"）</summary>
    public required string Scheme { get; init; }
    public required string Route { get; init; }
    public required string[] Segments { get; init; }
    public required IReadOnlyDictionary<string, string> Query { get; init; }

    /// <summary>
    ///     获取查询参数值
    /// </summary>
    public string GetQuery(string key, string? defaultValue = null)
    {
        return Query.TryGetValue(key, out var value) ? value : (defaultValue ?? string.Empty);
    }
}