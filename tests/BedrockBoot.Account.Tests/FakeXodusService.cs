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
using System.Text;
using System.Text.Json;

namespace BedrockBoot.Account.Tests;

internal sealed record FakeServiceIdentity(string Service, int ProcessId, string SocketPath, string LogFilter);

// This test process is the entire fake service. It implements ping and synthetic identity/log
// probes only: it never loads Xodus, requests tokens, opens a keychain, or calls a remote API.
internal static class FakeXodusService
{
    internal const uint Magic = 0x58445358;
    internal const ushort IdentityRequest = 90;
    internal const ushort IdentityReply = 91;
    internal const ushort LogRequest = 92;
    internal const ushort LogReply = 93;

    internal static async Task<int> RunAsync()
    {
        try
        {
            var socketPath = Environment.GetEnvironmentVariable("XODUS_SOCKET") ?? "";
            var service = Environment.GetEnvironmentVariable("XODUS_KEYCHAIN_SERVICE") ?? "";
            var logFilter = Environment.GetEnvironmentVariable("XODUS_LOG") ?? "";
            var root = Path.GetDirectoryName(socketPath) ?? "";
            if (!Directory.Exists(root) ||
                !string.Equals(Path.GetDirectoryName(root), "/tmp", StringComparison.Ordinal) ||
                !Path.GetFileName(root).StartsWith("bb-account-", StringComparison.Ordinal) ||
                !string.Equals(socketPath, Path.Combine(root, "service.sock"), StringComparison.Ordinal) ||
                !service.StartsWith("test.bedrockboot.account.", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing to run the fake service outside its owned fixture.");

            var identity = new FakeServiceIdentity(service, Environment.ProcessId, socketPath, logFilter);
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(socketPath));
            listener.Listen(32);
            File.WriteAllText(Path.Combine(root, $"start-{identity.ProcessId}.json"), JsonSerializer.Serialize(identity));
            await Console.Out.WriteLineAsync("fake stdout ready");
            await Console.Error.WriteLineAsync("fake stderr ready");
            while (true)
            {
                var socket = await listener.AcceptAsync();
                _ = HandleClientAsync(socket, identity);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Fake service failed: {ex}");
            return 1;
        }
    }

    private static async Task HandleClientAsync(Socket socket, FakeServiceIdentity identity)
    {
        using (socket)
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            try
            {
                await using var stream = new NetworkStream(socket, ownsSocket: false);
                while (true)
                {
                    var (type, payload) = await ReadFrameAsync(stream, timeout.Token);
                    switch (type)
                    {
                        case 1:
                            await WriteFrameAsync(stream, 2, payload, timeout.Token);
                            break;
                        case IdentityRequest:
                            await WriteFrameAsync(stream, IdentityReply, JsonSerializer.SerializeToUtf8Bytes(identity), timeout.Token);
                            break;
                        case LogRequest:
                            var command = Encoding.UTF8.GetString(payload);
                            if (command == "refuse")
                                await Console.Error.WriteLineAsync("refused the user's token (synthetic fixture)");
                            else if (command == "license")
                                await Console.Out.WriteLineAsync("Game license for synthetic fixture");
                            else
                                throw new InvalidDataException("Unknown fake log command.");
                            await WriteFrameAsync(stream, LogReply, payload, timeout.Token);
                            break;
                        default:
                            throw new InvalidDataException("The fake accepts only ping and synthetic test probes.");
                    }
                }
            }
            catch (Exception ex) when (ex is EndOfStreamException or IOException or SocketException or OperationCanceledException)
            {
                // The manager's ping probe and TCP clients intentionally close their connections.
            }
        }
    }

    internal static async Task WriteFrameAsync(Stream stream, ushort type, byte[] payload, CancellationToken token)
    {
        if (payload.Length > ushort.MaxValue) throw new InvalidDataException("Fixture frame is too large.");
        var frame = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), type);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), (ushort)payload.Length);
        payload.CopyTo(frame, 8);
        await stream.WriteAsync(frame, token);
        await stream.FlushAsync(token);
    }

    internal static async Task<(ushort Type, byte[] Payload)> ReadFrameAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, token);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4)) != Magic)
            throw new InvalidDataException("Invalid fixture frame header.");
        var type = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4, 2));
        var length = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6, 2));
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token);
        return (type, payload);
    }
}
