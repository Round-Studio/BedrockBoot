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
using System.Net.Sockets;

namespace BedrockBoot.MacOS.Models.Runtime;

/// <summary>
///     轻量级离线 Xodus Unix-domain socket 占位服务。
///     当未运行真实的 xodus-service 时，避免 xgameruntime.dll 弹出阻塞式
///     "Xodus Socket is not available!" 警告框并允许游戏以未登录状态继续加载。
/// </summary>
public sealed class XodusOfflineStub : IDisposable
{
    private const uint ProtoMagic = 0x58445350; // "XDSP"

    private readonly string _socketPath;
    private readonly CancellationTokenSource _cts = new();
    private Socket? _listener;
    private Task? _acceptLoop;
    private bool _ownsSocket;

    public XodusOfflineStub(string socketPath)
    {
        _socketPath = socketPath;
    }

    public bool StartIfMissing()
    {
        if (CanConnectExisting(_socketPath))
            return false;

        TryDeleteSocketFile(_socketPath);

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
        try
        {
            File.SetUnixFileMode(_socketPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite);
        }
        catch
        {
            // 非关键：保持默认权限
        }

        listener.Listen(8);
        _listener = listener;
        _ownsSocket = true;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        Console.WriteLine($@"[xodus-stub] 已启动离线占位服务: {_socketPath}");
        return true;
    }

    private static bool CanConnectExisting(string socketPath)
    {
        if (!File.Exists(socketPath)) return false;
        try
        {
            using var test = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            test.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task AcceptLoopAsync(Socket listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await listener.AcceptAsync(token);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, token), token);
        }
    }

    private static async Task HandleClientAsync(Socket client, CancellationToken token)
    {
        using (client)
        {
            var header = new byte[8];
            var reply = new byte[8];
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (!await ReceiveExactAsync(client, header, token))
                        break;

                    var magic = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
                    var msgType = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4, 2));
                    var length = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6, 2));

                    if (length > 0)
                    {
                        var payload = new byte[length];
                        if (!await ReceiveExactAsync(client, payload, token))
                            break;
                    }

                    if (magic != ProtoMagic)
                        break;

                    BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(0, 4), ProtoMagic);
                    BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(4, 2), (ushort)(msgType + 1));
                    BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(6, 2), 0);
                    await client.SendAsync(reply, SocketFlags.None, token);
                }
            }
            catch
            {
                // 客户端断开或服务停止
            }
        }
    }

    private static async Task<bool> ReceiveExactAsync(Socket socket, byte[] buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var received = await socket.ReceiveAsync(buffer.AsMemory(offset, buffer.Length - offset), SocketFlags.None, token);
            if (received <= 0)
                return false;
            offset += received;
        }

        return true;
    }

    private static void TryDeleteSocketFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // ignore
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Dispose(); } catch { /* ignore */ }
        if (_ownsSocket)
            TryDeleteSocketFile(_socketPath);
        _cts.Dispose();
    }
}
