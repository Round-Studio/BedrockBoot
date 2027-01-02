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

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using BedrockBoot.MacOS.Models.Runtime;

namespace BedrockBoot.Account.Tests;

internal static partial class Program
{
    private static void TestManagerProfileSelection()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        var before = File.ReadAllText(fixture.ProfilesPath);
        var selected = XodusServiceManager.GetProfileForAccount(BuidB, "Account B renamed");
        Equal(before, File.ReadAllText(fixture.ProfilesPath));
        Equal("Account B", selected.Name);
        Equal("b", selected.Id);
        Equal(ServiceB, selected.KeychainService);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
        Equal(ServiceA, XodusServiceManager.CurrentKeychainService);
        Equal(BuidA, XodusServiceManager.LoadProfiles().Profiles[0].BoundBuid);
        Equal(0, fixture.StartCount);
    }

    private static void TestManagerRejectsInvalidProfiles()
    {
        using var fixture = new ManagerFixture();
        Check(!File.Exists(fixture.ProfilesPath), "A new fixture already has profiles.");
        RejectsProfile(() => XodusServiceManager.GetProfileForAccount(BuidB, "Account B"));
        Check(!File.Exists(fixture.ProfilesPath), "An unmapped account created a persisted default profile.");

        XodusProfilesStore[] invalidStores =
        [
            Store(Profile("a", "Account A", BuidA, ServiceA)),
            Store(Profile("a", "Account B", BuidA, ServiceA)),
            Store(Profile("a", "Account A", BuidA, ServiceA),
                Profile("b1", "Account B", BuidB, ServiceB), Profile("b2", "B duplicate", BuidB, "test.duplicate")),
            Store(Profile("a", "Account A", BuidA, ServiceA),
                Profile("b1", "Account B", null, ServiceB), Profile("b2", "ACCOUNT B", "", "test.duplicate")),
            Store(Profile("a", "Account A", BuidA, ServiceA), Profile("b", "Account B", BuidB, ServiceA)),
            Store(Profile("a", "Account A", BuidA, ServiceA), Profile("b", "Account B", BuidB, "")),
            Store(Profile("a", "Account A", BuidA, ServiceA), Profile("b", "Account B", null, " \t"))
        ];
        foreach (var store in invalidStores)
        {
            XodusServiceManager.SaveProfiles(store);
            var before = File.ReadAllText(fixture.ProfilesPath);
            RejectsProfile(() => XodusServiceManager.GetProfileForAccount(BuidB, "Account B"));
            Equal(before, File.ReadAllText(fixture.ProfilesPath));
            Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
        }
        Equal(0, fixture.StartCount);
    }

    private static void TestManagerFixtureLogs()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceA));
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceB));
        fixture.WriteLog(Started(ServiceA), LogLine(ServiceA, "entry not found"),
            Started(ServiceB, 2), LogLine(ServiceB, "Game license for synthetic B", 2));
        Equal(true, XodusServiceManager.LastSessionHadAuthRefusal()); // Default A, not the last account in the file.
        Equal(true, XodusServiceManager.LastSessionHadAuthRefusal(ServiceA));
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceB));
        fixture.WriteLog(Started(ServiceA), LogLine(ServiceA, "Game license for synthetic A"),
            Started(ServiceB, 2), LogLine(ServiceB, "need signing in again", 2));
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal());
        Equal(true, XodusServiceManager.LastSessionHadAuthRefusal(ServiceB));
        fixture.WriteLog("xodus-service started (pid=1)", "refused the user's token");
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceA));
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceB));
        Equal(0, fixture.StartCount);
    }

    private static async Task TestExplicitServiceEnvironmentAsync()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        var profile = XodusServiceManager.GetProfileForAccount(BuidB, "Account B");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var socket = await XodusServiceManager.EnsureRunningAsync(token: timeout.Token, keychainService: profile.KeychainService);
        Equal(MacrockPaths.ManagedXodusSocket, socket);
        var identity = await QueryIdentityAsync(socket!);
        AssertIdentity(identity, ServiceB);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
        Equal(ServiceA, XodusServiceManager.CurrentKeychainService);
        Equal(1, fixture.StartCount);
        Check(await XodusServiceManager.PingAsync(socket!, timeout.Token), "The real manager could not ping the fake service.");
        await AssertFakeLogOutputAsync(fixture, identity);
        await EmitLogAsync(socket!, "refuse");
        await WaitUntilAsync(() => XodusServiceManager.LastSessionHadAuthRefusal(ServiceB), fixture);
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceA));
        await EmitLogAsync(socket!, "license");
        await WaitUntilAsync(() => !XodusServiceManager.LastSessionHadAuthRefusal(ServiceB), fixture);
    }

    private static async Task TestSameAccountReuseAsync()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var statuses = 0;
        void OnStatus(string _) => Interlocked.Increment(ref statuses);
        var socket = await XodusServiceManager.EnsureRunningAsync(OnStatus, timeout.Token, ServiceB);
        Equal(MacrockPaths.ManagedXodusSocket, socket);
        var first = await QueryIdentityAsync(socket!);
        for (var i = 0; i < 3; i++)
        {
            Equal(socket, await XodusServiceManager.EnsureRunningAsync(OnStatus, timeout.Token, ServiceB));
            Equal(first.ProcessId, (await QueryIdentityAsync(socket!)).ProcessId);
        }
        var endpoint = await XodusServiceManager.EnsureTcpEndpointAsync(OnStatus, timeout.Token, ServiceB);
        Check(endpoint != null && endpoint.StartsWith("tcp://127.0.0.1:", StringComparison.Ordinal), "The bridge is not loopback-only.");
        var tcpIdentity = await QueryIdentityAsync(endpoint!);
        AssertIdentity(tcpIdentity, ServiceB);
        Equal(first.ProcessId, tcpIdentity.ProcessId);
        Equal(endpoint, await XodusServiceManager.EnsureTcpEndpointAsync(OnStatus, timeout.Token, ServiceB));
        Equal(1, statuses);
        Equal(1, fixture.StartCount);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
    }

    private static async Task TestAccountSwitchAsync()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var socketA = await XodusServiceManager.EnsureRunningAsync(token: timeout.Token, keychainService: ServiceA);
        Equal(MacrockPaths.ManagedXodusSocket, socketA);
        var first = await QueryIdentityAsync(socketA!);
        AssertIdentity(first, ServiceA);
        using var ownedA = Process.GetProcessById(first.ProcessId);
        var oldEndpoint = await XodusServiceManager.EnsureTcpEndpointAsync(token: timeout.Token, keychainService: ServiceA);
        Equal(first.ProcessId, (await QueryIdentityAsync(oldEndpoint!)).ProcessId);
        await AssertFakeLogOutputAsync(fixture, first);
        await EmitLogAsync(socketA!, "refuse");
        await WaitUntilAsync(() => XodusServiceManager.LastSessionHadAuthRefusal(ServiceA), fixture);

        var socketB = await XodusServiceManager.EnsureRunningAsync(token: timeout.Token, keychainService: ServiceB);
        Equal(MacrockPaths.ManagedXodusSocket, socketB);
        var second = await QueryIdentityAsync(socketB!);
        AssertIdentity(second, ServiceB);
        Check(first.ProcessId != second.ProcessId, "Switching accounts reused A's fake process.");
        Check(ownedA.HasExited, "A's owned fake process is still running after the switch to B.");
        var endpointB = await XodusServiceManager.EnsureTcpEndpointAsync(token: timeout.Token, keychainService: ServiceB);
        AssertIdentity(await QueryIdentityAsync(endpointB!), ServiceB);
        Equal(second.ProcessId, (await QueryIdentityAsync(endpointB!)).ProcessId);
        Equal(endpointB, await XodusServiceManager.EnsureTcpEndpointAsync(token: timeout.Token, keychainService: ServiceB));
        Equal(2, fixture.StartCount);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
        Equal(ServiceA, XodusServiceManager.CurrentKeychainService);
        await AssertFakeLogOutputAsync(fixture, second);
        Equal(true, XodusServiceManager.LastSessionHadAuthRefusal(ServiceA));
        Equal(false, XodusServiceManager.LastSessionHadAuthRefusal(ServiceB));
        await EmitLogAsync(endpointB!, "refuse");
        await WaitUntilAsync(() => XodusServiceManager.LastSessionHadAuthRefusal(ServiceB), fixture);
        await EmitLogAsync(endpointB!, "license");
        await WaitUntilAsync(() => !XodusServiceManager.LastSessionHadAuthRefusal(ServiceB), fixture);
        Equal(true, XodusServiceManager.LastSessionHadAuthRefusal(ServiceA));
    }

    private static async Task TestConcurrentServiceStartAsync()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var statuses = 0;
        void OnStatus(string _) => Interlocked.Increment(ref statuses);
        var tasks = Enumerable.Range(0, 12).Select(index => index % 2 == 0
            ? XodusServiceManager.EnsureRunningAsync(OnStatus, timeout.Token, ServiceB)
            : XodusServiceManager.EnsureTcpEndpointAsync(OnStatus, timeout.Token, ServiceB)).ToArray();
        var results = await Task.WhenAll(tasks);
        int? processId = null;
        for (var i = 0; i < results.Length; i++)
        {
            Check(!string.IsNullOrWhiteSpace(results[i]), "A concurrent startup returned no endpoint.");
            if (i % 2 == 0) Equal(MacrockPaths.ManagedXodusSocket, results[i]);
            var identity = await QueryIdentityAsync(results[i]!);
            AssertIdentity(identity, ServiceB);
            processId ??= identity.ProcessId;
            Equal(processId.Value, identity.ProcessId);
        }
        Equal(1, statuses);
        Equal(1, fixture.StartCount);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
    }

    private static void AssertIdentity(FakeServiceIdentity identity, string service)
    {
        Equal(service, identity.Service);
        Equal(MacrockPaths.ManagedXodusSocket, identity.SocketPath);
        Equal("xodus_service=info", identity.LogFilter);
        Check(identity.ProcessId > 0 && identity.ProcessId != Environment.ProcessId, "The fake service is not an owned child process.");
    }

    private static async Task<FakeServiceIdentity> QueryIdentityAsync(string endpoint)
    {
        var response = await ProbeAsync(endpoint, FakeXodusService.IdentityRequest, Array.Empty<byte>());
        Equal(FakeXodusService.IdentityReply, response.Type);
        return JsonSerializer.Deserialize<FakeServiceIdentity>(response.Payload)
               ?? throw new InvalidDataException("The fake service did not return its synthetic identity.");
    }

    private static async Task EmitLogAsync(string endpoint, string command)
    {
        var response = await ProbeAsync(endpoint, FakeXodusService.LogRequest, Encoding.UTF8.GetBytes(command));
        Equal(FakeXodusService.LogReply, response.Type);
        Equal(command, Encoding.UTF8.GetString(response.Payload));
    }

    private static async Task<(ushort Type, byte[] Payload)> ProbeAsync(string endpoint, ushort type, byte[] payload)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        if (endpoint.StartsWith("tcp://", StringComparison.Ordinal))
        {
            var uri = new Uri(endpoint);
            Equal("127.0.0.1", uri.Host);
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(IPAddress.Loopback, uri.Port, timeout.Token);
            await using var stream = client.GetStream();
            await FakeXodusService.WriteFrameAsync(stream, type, payload, timeout.Token);
            return await FakeXodusService.ReadFrameAsync(stream, timeout.Token);
        }
        Equal(MacrockPaths.ManagedXodusSocket, endpoint);
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint), timeout.Token);
        await using var unixStream = new NetworkStream(socket, ownsSocket: false);
        await FakeXodusService.WriteFrameAsync(unixStream, type, payload, timeout.Token);
        return await FakeXodusService.ReadFrameAsync(unixStream, timeout.Token);
    }

    private static async Task AssertFakeLogOutputAsync(ManagerFixture fixture, FakeServiceIdentity identity)
    {
        var prefix = XodusAccountSelection.SessionLogPrefix(identity.Service, identity.ProcessId);
        await WaitUntilAsync(() =>
        {
            var lines = fixture.ReadLogLines();
            return lines.Any(line => line.StartsWith(prefix, StringComparison.Ordinal) && line.Contains("xodus-service started", StringComparison.Ordinal)) &&
                   lines.Contains(prefix + "fake stdout ready") && lines.Contains(prefix + "fake stderr ready");
        }, fixture);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, ManagerFixture fixture)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed >= TimeSpan.FromSeconds(5))
                throw new TimeoutException("Timed out waiting for fixture logging.\n" + string.Join('\n', fixture.ReadLogLines()));
            await Task.Delay(25);
        }
    }

    private sealed class ManagerFixture : IDisposable
    {
        internal string Root { get; } = "/tmp/bb-account-" + Guid.NewGuid().ToString("N")[..16];
        internal string ProfilesPath => Path.Combine(Root, "xodus", "profiles.json");
        private string LogPath => Path.Combine(Root, "logs", "xodus-service.log");
        internal int StartCount => Directory.GetFiles(Root, "start-*.json").Length;

        internal ManagerFixture()
        {
            Check(!Directory.Exists(Root), "The randomly generated fixture directory already exists.");
            Directory.CreateDirectory(Root);
            MacrockPaths.SetTestRoot(Root);
            Directory.CreateDirectory(MacrockPaths.XodusDir);
            Directory.CreateDirectory(MacrockPaths.LogsDir);
            var host = Environment.ProcessPath ?? throw new InvalidOperationException("Missing test process path.");
            var command = ShellQuote(host);
            if (string.Equals(Path.GetFileNameWithoutExtension(host), "dotnet", StringComparison.OrdinalIgnoreCase))
                command += " " + ShellQuote(Assembly.GetExecutingAssembly().Location);
            File.WriteAllText(MacrockPaths.XodusServiceBinary,
                "#!/bin/sh\nexec " + command + " --fake-xodus-service\n");
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
                File.SetUnixFileMode(MacrockPaths.XodusServiceBinary,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        internal void WriteLog(params string[] lines) => File.WriteAllLines(LogPath, lines);
        internal string[] ReadLogLines() => File.Exists(LogPath) ? File.ReadAllLines(LogPath) : Array.Empty<string>();

        public void Dispose()
        {
            // Stop can only own the child fake process and socket under the stub's current fixture.
            // Its orphan-path equality check cannot match an installed Xodus binary.
            XodusServiceManager.Stop();
            Check(!File.Exists(MacrockPaths.ManagedXodusSocket), "The fake service socket was not removed.");
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }

    private static string ShellQuote(string text) => "'" + text.Replace("'", "'\"'\"'") + "'";
}
