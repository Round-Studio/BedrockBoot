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

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     多账户启动（仅 GDK）的"进程 + 管道"部分：挂起创建游戏进程、建一次性命名管道、
///     把启动器准备好的 Xbox 会话交给游戏里的 XUser 桥（内置于 PreLoad.NET.dll）。
///     令牌申请在 <see cref="XboxSessionAuth"/>。
///     <para>源自 Xuser（xgameruntime）仓库的 XUserLauncher.Core。</para>
/// </summary>
internal sealed class XboxSessionLauncher
{
    public string? GameFolder { get; }

    private XUserPipeServer? _pipeServer;

    /// <param name="gameConfigFile">实例的 config\BedrockBoot2\config.json。</param>
    public XboxSessionLauncher(string gameConfigFile)
    {
        if (!gameConfigFile.Contains("BedrockBoot2", StringComparison.Ordinal))
            throw new InvalidOperationException("非 BedrockBoot 管理的游戏实例");

        GameFolder = Path.GetDirectoryName(
            Path.GetDirectoryName(
                Path.GetDirectoryName(gameConfigFile)
            )
        );

        EnsureBedrockBootInstance();
    }

    /// <summary>
    /// 启动游戏并注入会话：挂起创建进程 → 建好管道 → 恢复主线程 → 等桥取走会话。
    /// 管道实例一定赶在 Resume 之前就存在（桥在 DllMain 里探测管道，建晚了会被当成没有会话）。
    /// 任何一步失败都会结束刚创建的进程并抛出异常。
    /// </summary>
    /// <param name="sessionPayload">UTF-8 JSON 会话载荷，键名见 PreLoad.NET 的 XUserBridge.Ipc.cs。</param>
    public async Task<SuspendedProcess> LaunchAndInjectAsync(
        string executable,
        string? arguments,
        string? workingDirectory,
        byte[] sessionPayload,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        EnsureBedrockBootInstance();

        SuspendedProcess process = SuspendedProcess.Start(executable, arguments, workingDirectory);
        try
        {
            _pipeServer = new XUserPipeServer((int)process.ProcessId, sessionPayload, timeout);
            _pipeServer.Create();

            Task serveTask = _pipeServer.ServeAsync(cancellationToken);
            process.Resume();
            await serveTask.ConfigureAwait(false);
            return process;
        }
        catch
        {
            // Stop 会关掉管道并清零它手里的会话载荷
            _pipeServer?.Stop();
            _pipeServer = null;
            process.Terminate();
            process.Dispose();
            throw;
        }
    }

    /// <summary>取消正在等待的会话传输并关闭管道。</summary>
    public void Stop()
    {
        _pipeServer?.Stop();
        _pipeServer = null;
    }

    private void EnsureBedrockBootInstance()
    {
        if (GameFolder is null || !File.Exists(Path.Combine(GameFolder, "config", "BedrockBoot2", ".bb.version")))
            throw new InvalidOperationException("非 BedrockBoot 管理的游戏实例");
    }
}
