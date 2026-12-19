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

using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     游戏内 XUser 桥的一次性会话管道：单实例、仅所有者可访问、只服务一个目标进程。
///     连上来的客户端必须是目标进程本身，会话写完即断开。
///     <para>源自 Xuser（xgameruntime）仓库的 XUserLauncher.Core。</para>
/// </summary>
internal sealed unsafe class XUserPipeServer : IDisposable
{
    /// <summary>头部长度，与 PreLoad.NET 内置桥的 PIPE_HEADER_SIZE 对应。</summary>
    public const int HeaderSize = 80;

    /// <summary>会话载荷上限，与 PreLoad.NET 内置桥的 MAX_PAYLOAD_SIZE 对应。</summary>
    public const int MaxPayloadSize = 256 * 1024;

    private const uint ProtocolVersion = 1;
    private const uint PipeAccessOutbound = 0x00000002;
    private const uint FileFlagFirstPipeInstance = 0x00080000;
    private const uint PipeTypeByte = 0;
    private const uint PipeReadModeByte = 0;
    private const uint PipeNowait = 0x00000001;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const uint ErrorNoData = 232;
    private const uint ErrorPipeConnected = 535;
    private const uint ErrorPipeListening = 536;
    private const uint SddlRevision1 = 1;

    private readonly uint _targetPid;
    private readonly TimeSpan _timeout;
    private byte[] _payload;
    private CancellationTokenSource? _cts;

    // 0 = 未创建或已关闭；Create 在调用线程上同步赋值，之后的读写都经过 Interlocked。
    private nint _pipe;

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        internal uint Length;
        internal nint SecurityDescriptor;
        internal int InheritHandle;
    }

    /// <param name="targetPid">目标游戏进程；管道名带这个 PID，服务端也会核对客户端 PID。</param>
    /// <param name="payload">UTF-8 JSON 会话载荷，键名见 PreLoad.NET 的 XUserBridge.Ipc.cs。</param>
    /// <param name="timeout">等待桥连上来的最长时间，默认 15 秒。</param>
    public XUserPipeServer(int targetPid, byte[] payload, TimeSpan? timeout = null)
    {
        ValidatePayload(payload);
        _targetPid = (uint)targetPid;
        _payload = payload;
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    /// <summary>会话载荷的长度约束：非空且不超过 <see cref="MaxPayloadSize"/>。</summary>
    public static void ValidatePayload(byte[] payload)
    {
        if (payload is null) throw new ArgumentNullException(nameof(payload));
        if (payload.Length is 0 or > MaxPayloadSize) throw new ArgumentOutOfRangeException(nameof(payload));
    }

    /// <summary>桥要连的管道名。</summary>
    public static string PipeNameFor(int gameProcessId) => $@"\\.\pipe\BedrockBoot.XUser.{gameProcessId}";

    /// <summary>
    /// 同步创建管道实例。游戏里的桥在 DllMain 里探测管道（只探测一次），
    /// 所以实例必须赶在游戏主线程恢复之前就存在：先 <see cref="Create"/>，再 Resume，
    /// 最后 <see cref="ServeAsync"/>。
    /// </summary>
    public void Create()
    {
        if (_pipe != 0) return;

        nint descriptor = 0;
        if (ConvertStringSecurityDescriptorToSecurityDescriptorW("D:P(A;;GA;;;SY)(A;;GA;;;OW)", SddlRevision1, &descriptor, null) == 0 || descriptor == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "创建 XUser 管道安全描述符失败。");
        }

        try
        {
            SecurityAttributes attributes = new()
            {
                Length = (uint)sizeof(SecurityAttributes),
                SecurityDescriptor = descriptor,
                InheritHandle = 0,
            };
            _pipe = CreateNamedPipeW(
                PipeNameFor((int)_targetPid),
                PipeAccessOutbound | FileFlagFirstPipeInstance,
                PipeTypeByte | PipeReadModeByte | PipeNowait | PipeRejectRemoteClients,
                1,
                (uint)(HeaderSize + _payload.Length),
                0,
                0,
                &attributes);
        }
        finally
        {
            LocalFree(descriptor);
        }

        if (_pipe == 0 || _pipe == -1)
        {
            _pipe = 0;
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "创建 XUser 一次性命名管道失败。");
        }
    }

    /// <summary>
    /// 等目标进程连上来，然后把会话写给它。须先调用 <see cref="Create"/>。
    /// </summary>
    public Task ServeAsync(CancellationToken cancellationToken = default)
    {
        nint pipe = Volatile.Read(ref _pipe);
        if (pipe == 0)
            throw new InvalidOperationException("管道尚未创建：请先调用 Create()，再恢复目标进程。");

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationToken linked = _cts.Token;
        return Task.Run(() => Serve(pipe, linked));
    }

    private void Serve(nint pipe, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + _timeout;
        bool connected = false;
        while (!connected && DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ConnectNamedPipe(pipe, 0) != 0)
            {
                connected = true;
                break;
            }

            uint error = (uint)Marshal.GetLastPInvokeError();
            if (error == ErrorPipeConnected)
            {
                connected = true;
                break;
            }

            if (error is not ErrorPipeListening and not ErrorNoData)
            {
                throw new Win32Exception((int)error, "等待 XUser 管道客户端失败。");
            }

            if (cancellationToken.WaitHandle.WaitOne(5)) cancellationToken.ThrowIfCancellationRequested();
        }

        if (!connected)
        {
            throw new TimeoutException($"XUser 桥未在 {_timeout.TotalSeconds:0} 秒内连接会话管道。");
        }

        uint clientPid = 0;
        if (GetNamedPipeClientProcessId(pipe, &clientPid) == 0 || clientPid != _targetPid)
        {
            throw new InvalidOperationException("XUser 会话管道连接者不是目标进程。");
        }

        byte[] payload = Volatile.Read(ref _payload);
        ulong issuedAt = (ulong)Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        ulong expiresAt = issuedAt + 60;
        byte[] digest = SHA256.HashData(payload);
        byte[] header = new byte[HeaderSize];
        try
        {
            "BRBOOTX1"u8.CopyTo(header.AsSpan(0, 8));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), ProtocolVersion);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), _targetPid);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16, 4), GetCurrentProcessId());
            BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(24, 8), issuedAt);
            BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(32, 8), expiresAt);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40, 4), (uint)payload.Length);
            digest.CopyTo(header, 48);
            WriteExactly(pipe, header);
            WriteExactly(pipe, payload);
            if (FlushFileBuffers(pipe) == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "刷新 XUser 管道失败。");
            DisconnectNamedPipe(pipe);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(header);
            CryptographicOperations.ZeroMemory(digest);
        }

        // 只服务一次：写完就关。Dispose 里再看到 0 就知道没什么可关的了。
        nint closed = Interlocked.Exchange(ref _pipe, 0);
        if (closed != 0 && closed != -1) CloseHandle(closed);
    }

    private static unsafe void WriteExactly(nint pipe, byte[] bytes)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            uint written = 0;
            fixed (byte* source = &bytes[offset])
            {
                if (WriteFile(pipe, source, (uint)(bytes.Length - offset), &written, 0) == 0 || written == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "命名管道提前关闭。");
                }
            }

            offset += checked((int)written);
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        Dispose();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        nint pipe = Interlocked.Exchange(ref _pipe, 0);
        if (pipe != 0 && pipe != -1) CloseHandle(pipe);
        if (_payload.Length != 0)
        {
            CryptographicOperations.ZeroMemory(_payload);
            Interlocked.Exchange(ref _payload, []);
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern unsafe nint CreateNamedPipeW(string name, uint openMode, uint pipeMode, uint maxInstances, uint outputBufferSize, uint inputBufferSize, uint defaultTimeout, SecurityAttributes* securityAttributes);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int ConnectNamedPipe(nint pipe, nint overlapped);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int DisconnectNamedPipe(nint pipe);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int GetNamedPipeClientProcessId(nint pipe, uint* processId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern unsafe int WriteFile(nint file, void* buffer, uint bytesToWrite, uint* bytesWritten, nint overlapped);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int FlushFileBuffers(nint file);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int CloseHandle(nint handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentProcessId();

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern unsafe int ConvertStringSecurityDescriptorToSecurityDescriptorW(string descriptor, uint revision, nint* securityDescriptor, uint* descriptorSize);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);
}
