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
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BedrockBoot.MacOS.Models.Runtime;

public sealed record XodusXboxTokens(string XstsToken, string Xuid, string UserHash, string? Gamertag);

public static class XodusServiceManager
{
    private const uint XmlMagic = 0x58445358; // "XDSX"
    private const ushort MsgTypePing = 1;
    private const ushort MsgTypePong = 2;
    private const ushort MsgTypeMsaTokenRequest = 3;
    private static readonly byte[] PingPayload = Encoding.UTF8.GetBytes("bedrockboot");
    private static readonly Regex ClientIdSanitizer =
        new(@"<ClientId>([0-9a-fA-F]{16})[^<]*</ClientId>", RegexOptions.Compiled);
    private static readonly HttpClient XboxAuthHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string XboxRpsScopeKey = "scope=service::user.auth.xboxlive.com::MBI_SSL&api-version=2.0";

    private static readonly object SyncLock = new();
    private static readonly SemaphoreSlim SignInLock = new(1, 1);
    private static readonly SemaphoreSlim ServiceStartLock = new(1, 1);
    private static readonly SemaphoreSlim LogWriteLock = new(1, 1);
    private static Process? _serviceProcess;
    private static string? _ownedSocketPath;
    private static string? _runningKeychainService;
    private static TcpListener? _tcpBridge;
    private static CancellationTokenSource? _tcpBridgeCts;
    private static int _tcpBridgePort;
    private static bool _exitHookRegistered;

    public static bool IsInstalled => File.Exists(MacrockPaths.XodusServiceBinary);
    public static bool IsCliInstalled => File.Exists(MacrockPaths.XodusCliBinary);

    private static string ProfilesFilePath => Path.Combine(MacrockPaths.XodusDir, "profiles.json");

    public static XodusProfilesStore LoadProfiles()
    {
        lock (SyncLock)
        {
            XodusProfilesStore? store = null;
            try
            {
                if (File.Exists(ProfilesFilePath))
                    store = JsonSerializer.Deserialize<XodusProfilesStore>(File.ReadAllText(ProfilesFilePath));
            }
            catch
            {
                store = null;
            }

            store ??= new XodusProfilesStore();
            if (store.Profiles.Count == 0)
            {
                store.Profiles.Add(new XodusAccountProfile
                {
                    Id = "default",
                    Name = "默认账号",
                    KeychainService = MacrockPaths.XodusKeychainService
                });
            }

            if (store.Profiles.All(p => !string.Equals(p.Id, store.ActiveProfileId, StringComparison.Ordinal)))
                store.ActiveProfileId = store.Profiles[0].Id;

            return store;
        }
    }

    public static void SaveProfiles(XodusProfilesStore store)
    {
        lock (SyncLock)
        {
            Directory.CreateDirectory(MacrockPaths.XodusDir);
            var json = JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ProfilesFilePath, json);
        }
    }

    public static XodusAccountProfile GetActiveProfile()
    {
        var store = LoadProfiles();
        return store.Profiles.FirstOrDefault(p => string.Equals(p.Id, store.ActiveProfileId, StringComparison.Ordinal))
               ?? store.Profiles[0];
    }

    public static string CurrentKeychainService => GetActiveProfile().KeychainService;

    public static XodusAccountProfile GetProfileForAccount(string buid, string? gamertag)
    {
        lock (SyncLock)
            return XodusAccountSelection.ResolveProfile(LoadProfiles(), buid, gamertag);
    }

    public static void ConfirmProfileForAccount(
        string profileId, string buid, string? gamertag, string? expectedXuid, string actualXuid)
    {
        XodusAccountSelection.EnsureMatchingXboxAccount(expectedXuid, actualXuid);
        lock (SyncLock)
        {
            var store = LoadProfiles();
            var profile = XodusAccountSelection.ResolveProfile(store, buid, gamertag);
            if (!string.Equals(profile.Id, profileId, StringComparison.Ordinal))
                throw new InvalidOperationException("所选账户的 Xodus 关联已更改，请重新启动游戏。");
            profile.BoundBuid = buid;
            profile.VerifiedXuid = actualXuid;
            if (!string.IsNullOrWhiteSpace(gamertag))
                profile.Name = gamertag;
            SaveProfiles(store);
        }
    }

    public static XodusAccountProfile AddProfile(string name)
    {
        var store = LoadProfiles();
        var id = "u" + Guid.NewGuid().ToString("N")[..8];
        var profile = new XodusAccountProfile
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? $"账号 {store.Profiles.Count + 1}" : name.Trim(),
            KeychainService = $"{MacrockPaths.XodusKeychainService}.{id}"
        };
        store.Profiles.Add(profile);
        SaveProfiles(store);
        return profile;
    }

    public static void SetActiveProfile(string profileId)
    {
        var store = LoadProfiles();
        var target = store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        if (target == null) return;

        store.ActiveProfileId = target.Id;
        SaveProfiles(store);
    }

    public static void RemoveProfile(string profileId)
    {
        var store = LoadProfiles();
        if (store.Profiles.Count <= 1) return;

        var target = store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        if (target == null) return;

        var wasActive = string.Equals(store.ActiveProfileId, target.Id, StringComparison.Ordinal);
        if (wasActive)
            Stop();

        ClearKeychainCredentials(target.KeychainService);
        store.Profiles.Remove(target);
        if (wasActive)
            store.ActiveProfileId = store.Profiles[0].Id;
        SaveProfiles(store);
    }

    public static (XodusAccountProfile Profile, bool CreatedNew) GetOrCreateProfileForLogin()
    {
        var store = LoadProfiles();
        var unbound = store.Profiles.FirstOrDefault(p =>
            string.IsNullOrEmpty(p.BoundBuid) && !HasKeychainCredentials(p.KeychainService));
        if (unbound != null)
            return (unbound, false);

        var profile = AddProfile($"账号 {store.Profiles.Count + 1}");
        return (profile, true);
    }

    public static void BindProfileToBuid(
        string profileId, string buid, string? gamertag = null, string? verifiedXuid = null)
    {
        var store = LoadProfiles();
        var target = store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        if (target == null) return;

        // Ensure a BUID is only bound to one Xodus profile.
        foreach (var p in store.Profiles)
        {
            if (!string.Equals(p.Id, profileId, StringComparison.Ordinal) &&
                string.Equals(p.BoundBuid, buid, StringComparison.Ordinal))
            {
                p.BoundBuid = null;
            }
        }

        target.BoundBuid = buid;
        target.VerifiedXuid = verifiedXuid;
        if (!string.IsNullOrWhiteSpace(gamertag))
            target.Name = gamertag;

        store.ActiveProfileId = target.Id;
        SaveProfiles(store);
    }

    public static void SetActiveProfileByBuid(string? buid, string? gamertag = null)
    {
        if (string.IsNullOrEmpty(buid))
            return;

        var store = LoadProfiles();
        var target = store.Profiles.FirstOrDefault(p => string.Equals(p.BoundBuid, buid, StringComparison.Ordinal));
        var backfilled = false;
        if (target == null && !string.IsNullOrWhiteSpace(gamertag))
        {
            target = store.Profiles.FirstOrDefault(p =>
                string.IsNullOrEmpty(p.BoundBuid) &&
                string.Equals(p.Name, gamertag, StringComparison.OrdinalIgnoreCase));
            if (target != null)
            {
                target.BoundBuid = buid;
                backfilled = true;
            }
        }

        if (target == null)
            return;

        var changed = !string.Equals(store.ActiveProfileId, target.Id, StringComparison.Ordinal);
        if (!changed && !backfilled)
            return;

        store.ActiveProfileId = target.Id;
        SaveProfiles(store);
    }

    public static void RemoveProfileByBuid(string buid)
    {
        if (string.IsNullOrEmpty(buid))
            return;

        var store = LoadProfiles();
        var target = store.Profiles.FirstOrDefault(p => string.Equals(p.BoundBuid, buid, StringComparison.Ordinal));
        if (target == null)
            return;

        if (store.Profiles.Count <= 1)
        {
            if (string.Equals(store.ActiveProfileId, target.Id, StringComparison.Ordinal))
                Stop();
            ClearKeychainCredentials(target.KeychainService);
            target.BoundBuid = null;
            target.VerifiedXuid = null;
            target.Name = "默认账号";
            SaveProfiles(store);
            return;
        }

        RemoveProfile(target.Id);
    }

    public static void DiscardUnusedProfile(string profileId)
    {
        var store = LoadProfiles();
        var target = store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        if (target == null || !string.IsNullOrEmpty(target.BoundBuid))
            return;

        if (store.Profiles.Count <= 1)
        {
            ClearKeychainCredentials(target.KeychainService);
            return;
        }

        RemoveProfile(target.Id);
    }

    public static async Task<XodusXboxTokens?> TryGetXboxTokensFromKeychainAsync(
        string keychainService,
        CancellationToken token = default)
    {
        try
        {
            var rpsTicket = await ReadXboxRpsTicketAsync(keychainService, token);
            if (string.IsNullOrWhiteSpace(rpsTicket))
                return null;

            var ticket = rpsTicket.StartsWith("d=", StringComparison.Ordinal)
                ? rpsTicket[2..]
                : rpsTicket;

            var userToken = await ExchangeXboxUserTokenAsync(ticket, token);
            if (string.IsNullOrWhiteSpace(userToken))
                return null;

            return await ExchangeXboxXstsAsync(userToken, token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[xodus] 换取 Xbox XSTS 凭据失败: {ex.GetType().Name}");
            return null;
        }
    }

    public static async Task<string?> TryFetchAndUpdateGamertagAsync(
        string profileId,
        CancellationToken token = default)
    {
        var store = LoadProfiles();
        var profile = store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        if (profile == null)
            return null;

        var xbox = await TryGetXboxTokensFromKeychainAsync(profile.KeychainService, token);
        var gamertag = xbox?.Gamertag;
        if (string.IsNullOrWhiteSpace(gamertag))
            return null;

        var latest = LoadProfiles();
        var target = latest.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));
        if (target != null && !string.Equals(target.Name, gamertag, StringComparison.Ordinal))
        {
            target.Name = gamertag;
            SaveProfiles(latest);
        }

        Console.WriteLine($"[xodus] 已自动获取 Gamertag: {gamertag}");
        return gamertag;
    }

    private static async Task<string?> ReadXboxRpsTicketAsync(string keychainService, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "/usr/bin/security",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("find-generic-password");
        psi.ArgumentList.Add("-s");
        psi.ArgumentList.Add(keychainService);
        psi.ArgumentList.Add("-a");
        psi.ArgumentList.Add("credentials");
        psi.ArgumentList.Add("-w");

        using var proc = Process.Start(psi);
        if (proc == null)
            return null;

        var outTask = proc.StandardOutput.ReadToEndAsync(token);
        var errTask = proc.StandardError.ReadToEndAsync(token);
        await proc.WaitForExitAsync(token);
        await errTask;
        if (proc.ExitCode != 0)
            return null;

        var raw = (await outTask).Trim();
        if (string.IsNullOrEmpty(raw))
            return null;

        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.TryGetProperty("user-tokens", out var userTokens) &&
            userTokens.ValueKind == JsonValueKind.Object &&
            userTokens.TryGetProperty(XboxRpsScopeKey, out var ticketElem) &&
            ticketElem.ValueKind == JsonValueKind.String)
        {
            return ticketElem.GetString();
        }

        return null;
    }

    private static async Task<string?> ExchangeXboxUserTokenAsync(string rpsTicket, CancellationToken token)
    {
        var payload = JsonSerializer.Serialize(new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = rpsTicket
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://user.auth.xboxlive.com/user/authenticate")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.TryAddWithoutValidation("x-xbl-contract-version", "1");

        using var resp = await XboxAuthHttp.SendAsync(req, token);
        if (!resp.IsSuccessStatusCode)
        {
            Console.WriteLine($"[xodus] user.auth.xboxlive.com 返回 {(int)resp.StatusCode}");
            return null;
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        if (doc.RootElement.TryGetProperty("Token", out var tokenElem) &&
            tokenElem.ValueKind == JsonValueKind.String)
        {
            return tokenElem.GetString();
        }

        return null;
    }

    private static async Task<XodusXboxTokens?> ExchangeXboxXstsAsync(string userToken, CancellationToken token)
    {
        var payload = JsonSerializer.Serialize(new
        {
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { userToken }
            },
            RelyingParty = "http://xboxlive.com",
            TokenType = "JWT"
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://xsts.auth.xboxlive.com/xsts/authorize")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.TryAddWithoutValidation("x-xbl-contract-version", "1");

        using var resp = await XboxAuthHttp.SendAsync(req, token);
        if (!resp.IsSuccessStatusCode)
        {
            Console.WriteLine($"[xodus] xsts.auth.xboxlive.com 返回 {(int)resp.StatusCode}");
            return null;
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var root = doc.RootElement;
        if (!root.TryGetProperty("Token", out var tokElem) || tokElem.ValueKind != JsonValueKind.String)
            return null;

        var xstsToken = tokElem.GetString();
        if (string.IsNullOrWhiteSpace(xstsToken))
            return null;

        string? xuid = null;
        string? uhs = null;
        string? gtg = null;
        if (root.TryGetProperty("DisplayClaims", out var claims) &&
            claims.TryGetProperty("xui", out var xui) &&
            xui.ValueKind == JsonValueKind.Array &&
            xui.GetArrayLength() > 0)
        {
            var first = xui[0];
            if (first.TryGetProperty("xid", out var xidElem) && xidElem.ValueKind == JsonValueKind.String)
                xuid = xidElem.GetString();
            if (first.TryGetProperty("uhs", out var uhsElem) && uhsElem.ValueKind == JsonValueKind.String)
                uhs = uhsElem.GetString();
            if (first.TryGetProperty("gtg", out var gtgElem) && gtgElem.ValueKind == JsonValueKind.String)
                gtg = gtgElem.GetString()?.Trim();
        }

        if (string.IsNullOrWhiteSpace(xuid) || string.IsNullOrWhiteSpace(uhs))
            return null;

        return new XodusXboxTokens(xstsToken, xuid, uhs, gtg);
    }

    public static bool HasKeychainCredentials(string? keychainService = null)
    {
        var service = string.IsNullOrWhiteSpace(keychainService) ? CurrentKeychainService : keychainService;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/security",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("find-generic-password");
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(service);
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add("credentials");

            using var proc = Process.Start(psi);
            if (proc == null)
                return false;

            proc.StandardOutput.BaseStream.CopyTo(Stream.Null);
            proc.StandardError.BaseStream.CopyTo(Stream.Null);
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool ClearKeychainCredentials(string? keychainService = null)
    {
        var service = string.IsNullOrWhiteSpace(keychainService) ? CurrentKeychainService : keychainService;
        lock (SyncLock)
        {
            var store = LoadProfiles();
            var verified = store.Profiles.Where(p =>
                string.Equals(p.KeychainService, service, StringComparison.Ordinal) && p.VerifiedXuid != null).ToList();
            foreach (var profile in verified)
                profile.VerifiedXuid = null;
            if (verified.Count > 0)
                SaveProfiles(store);
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/security",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("delete-generic-password");
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(service);
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add("credentials");

            using var proc = Process.Start(psi);
            if (proc == null)
                return false;

            proc.StandardOutput.BaseStream.CopyTo(Stream.Null);
            proc.StandardError.BaseStream.CopyTo(Stream.Null);
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool LastSessionHadAuthRefusal(string? keychainService = null)
    {
        try
        {
            var service = string.IsNullOrWhiteSpace(keychainService) ? CurrentKeychainService : keychainService;
            var logPath = Path.Combine(MacrockPaths.LogsDir, "xodus-service.log");
            return File.Exists(logPath) &&
                   XodusAccountSelection.LastSessionHadAuthRefusal(File.ReadLines(logPath), service);
        }
        catch
        {
            return false;
        }
    }

    public static async Task EnsureCliInstalledAsync(CancellationToken token = default)
    {
        if (IsCliInstalled)
            return;

        await TryInstallFromBundleAsync(token);
        if (IsCliInstalled)
            return;

        await MacOSWineInstaller.DownloadAndInstallXodusAsync(null, token);
    }

    public static async Task<bool> PingAsync(string socketPath, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(socketPath) || !File.Exists(socketPath))
            return false;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), timeoutCts.Token);

            var frame = new byte[8 + PingPayload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), XmlMagic);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), MsgTypePing);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6, 2), (ushort)PingPayload.Length);
            PingPayload.CopyTo(frame.AsSpan(8));

            var sent = 0;
            while (sent < frame.Length)
                sent += await socket.SendAsync(frame.AsMemory(sent), SocketFlags.None, timeoutCts.Token);

            var header = new byte[8];
            if (!await ReceiveExactAsync(socket, header, timeoutCts.Token))
                return false;

            var magic = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
            var type = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4, 2));
            var len = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6, 2));
            if (magic != XmlMagic || type != MsgTypePong || len != PingPayload.Length)
                return false;

            var reply = new byte[len];
            if (!await ReceiveExactAsync(socket, reply, timeoutCts.Token))
                return false;

            return reply.AsSpan().SequenceEqual(PingPayload);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<string?> EnsureRunningAsync(
        Action<string>? onStatus = null,
        CancellationToken token = default,
        string? keychainService = null)
    {
        var service = string.IsNullOrWhiteSpace(keychainService) ? CurrentKeychainService : keychainService;
        await ServiceStartLock.WaitAsync(token);
        try
        {
            return await EnsureRunningCoreAsync(service, onStatus, token);
        }
        finally
        {
            ServiceStartLock.Release();
        }
    }

    private static async Task<string?> EnsureRunningCoreAsync(
        string keychainService,
        Action<string>? onStatus,
        CancellationToken token)
    {
        if (!IsInstalled)
            return null;

        EnsureExecutable(MacrockPaths.XodusServiceBinary);
        var socketPath = MacrockPaths.ManagedXodusSocket;
        bool canReuse;
        lock (SyncLock)
        {
            canReuse = _serviceProcess is { HasExited: false } &&
                       XodusAccountSelection.CanReuseService(_runningKeychainService, keychainService);
        }

        if (canReuse && await PingAsync(socketPath, token))
            return socketPath;

        Stop();
        TryDeleteFile(socketPath);

        Directory.CreateDirectory(MacrockPaths.LogsDir);
        var logPath = Path.Combine(MacrockPaths.LogsDir, "xodus-service.log");

        var psi = new ProcessStartInfo
        {
            FileName = MacrockPaths.XodusServiceBinary,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.Environment["XODUS_SOCKET"] = socketPath;
        psi.Environment["XODUS_KEYCHAIN_SERVICE"] = keychainService;
        psi.Environment["XODUS_LOG"] = "xodus_service=info";

        onStatus?.Invoke("正在启动 Xodus Xbox 认证服务...");
        var proc = Process.Start(psi);
        if (proc == null)
        {
            Console.WriteLine("[xodus] 无法启动 xodus-service 进程。");
            return null;
        }

        lock (SyncLock)
        {
            _serviceProcess = proc;
            _ownedSocketPath = socketPath;
            _runningKeychainService = keychainService;
            if (!_exitHookRegistered)
            {
                _exitHookRegistered = true;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
            }
        }

        var sessionLogPrefix = XodusAccountSelection.SessionLogPrefix(keychainService, proc.Id);
        _ = Task.Run(async () =>
        {
            try
            {
                await AppendServiceLogLineAsync(logPath,
                    $"{sessionLogPrefix}[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] xodus-service started");
                var outTask = PumpLinesAsync(proc.StandardOutput, logPath, sessionLogPrefix);
                var errTask = PumpLinesAsync(proc.StandardError, logPath, sessionLogPrefix);
                await Task.WhenAll(outTask, errTask);
            }
            catch
            {
                // best-effort logging
            }
        }, CancellationToken.None);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline && !token.IsCancellationRequested)
        {
            if (proc.HasExited)
            {
                Console.WriteLine($"[xodus] xodus-service 提前退出 (exit {proc.ExitCode})，详见 {logPath}");
                Stop();
                return null;
            }

            if (await PingAsync(socketPath, token))
            {
                Console.WriteLine($"[xodus] xodus-service 已就绪: {socketPath}");
                return socketPath;
            }

            await Task.Delay(250, token);
        }

        Console.WriteLine($"[xodus] xodus-service 启动超时，详见 {logPath}");
        Stop();
        return null;
    }

    public static async Task<string?> EnsureTcpEndpointAsync(
        Action<string>? onStatus = null,
        CancellationToken token = default,
        string? keychainService = null)
    {
        var service = string.IsNullOrWhiteSpace(keychainService) ? CurrentKeychainService : keychainService;
        await ServiceStartLock.WaitAsync(token);
        try
        {
            var unixSocket = await EnsureRunningCoreAsync(service, onStatus, token);
            if (string.IsNullOrEmpty(unixSocket))
                return null;

            lock (SyncLock)
            {
                if (!XodusAccountSelection.CanReuseService(_runningKeychainService, service))
                    return null;
                if (_tcpBridge != null && _tcpBridgePort > 0)
                    return $"tcp://127.0.0.1:{_tcpBridgePort}";

                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var cts = new CancellationTokenSource();

                _tcpBridge = listener;
                _tcpBridgeCts = cts;
                _tcpBridgePort = port;

                _ = Task.Run(() => RunTcpBridgeLoopAsync(listener, unixSocket, cts.Token), CancellationToken.None);
                Console.WriteLine($"[xodus] TCP 桥接已启动: tcp://127.0.0.1:{port} -> {unixSocket}");
                return $"tcp://127.0.0.1:{port}";
            }
        }
        finally
        {
            ServiceStartLock.Release();
        }
    }

    private static async Task RunTcpBridgeLoopAsync(TcpListener listener, string unixSocketPath, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token);
            }
            catch
            {
                break;
            }

            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try
                    {
                        using var unixSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                        await unixSocket.ConnectAsync(new UnixDomainSocketEndPoint(unixSocketPath), token);

                        await using var tcpStream = client.GetStream();
                        await using var unixStream = new NetworkStream(unixSocket, ownsSocket: false);

                        var toUnix = PumpWineToXodusAsync(tcpStream, unixStream, unixSocket, token);
                        var toTcp = PumpAndHalfCloseAsync(unixStream, tcpStream, client.Client, token);
                        await Task.WhenAll(toUnix, toTcp);
                    }
                    catch
                    {
                        // connection closed or failed
                    }
                }
            }, CancellationToken.None);
        }
    }

    private static async Task PumpWineToXodusAsync(Stream src, Stream dst, Socket dstSocket, CancellationToken token)
    {
        var recvBuf = new byte[65536];
        using var pending = new MemoryStream();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var read = await src.ReadAsync(recvBuf, token);
                if (read <= 0)
                    break;

                pending.Write(recvBuf, 0, read);

                var data = pending.GetBuffer();
                var total = (int)pending.Length;
                var offset = 0;

                while (total - offset >= 8)
                {
                    var magic = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
                    if (magic != XmlMagic)
                    {
                        await dst.WriteAsync(data.AsMemory(offset, total - offset), token);
                        offset = total;
                        break;
                    }

                    var type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 4, 2));
                    var len = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 6, 2));
                    var frameLen = 8 + len;
                    if (total - offset < frameLen)
                        break;

                    if (type == MsgTypeMsaTokenRequest && len > 0)
                    {
                        var rawPayload = data.AsSpan(offset + 8, len).TrimEnd((byte)0);
                        var xml = Encoding.UTF8.GetString(rawPayload);
                        var fixedXml = ClientIdSanitizer.Replace(xml, "<ClientId>$1</ClientId>");
                        var fixedBytes = Encoding.UTF8.GetBytes(fixedXml);

                        var outFrame = new byte[8 + fixedBytes.Length];
                        BinaryPrimitives.WriteUInt32LittleEndian(outFrame.AsSpan(0, 4), magic);
                        BinaryPrimitives.WriteUInt16LittleEndian(outFrame.AsSpan(4, 2), type);
                        BinaryPrimitives.WriteUInt16LittleEndian(outFrame.AsSpan(6, 2), (ushort)fixedBytes.Length);
                        fixedBytes.CopyTo(outFrame.AsSpan(8));
                        await dst.WriteAsync(outFrame, token);
                    }
                    else
                    {
                        await dst.WriteAsync(data.AsMemory(offset, frameLen), token);
                    }

                    offset += frameLen;
                }

                if (offset > 0)
                {
                    var remaining = total - offset;
                    if (remaining > 0)
                        Buffer.BlockCopy(data, offset, data, 0, remaining);
                    pending.SetLength(remaining);
                }
            }

            if (pending.Length > 0)
                await dst.WriteAsync(pending.GetBuffer().AsMemory(0, (int)pending.Length), token);

            await dst.FlushAsync(token);
        }
        catch
        {
            // ignore disconnect errors
        }
        finally
        {
            try
            {
                dstSocket.Shutdown(SocketShutdown.Send);
            }
            catch
            {
                // ignore if already closed
            }
        }
    }

    private static async Task PumpAndHalfCloseAsync(Stream src, Stream dst, Socket dstSocket, CancellationToken token)
    {
        try
        {
            await src.CopyToAsync(dst, token);
            await dst.FlushAsync(token);
        }
        catch
        {
            // ignore disconnect errors
        }
        finally
        {
            try
            {
                dstSocket.Shutdown(SocketShutdown.Send);
            }
            catch
            {
                // ignore if already closed
            }
        }
    }

    public static async Task<bool> InteractiveSignInAsync(
        Action<string>? onStatus = null,
        CancellationToken token = default,
        string? keychainService = null)
    {
        var result = await InteractiveSignInDetailedAsync(onStatus, token, keychainService);
        return result.Succeeded;
    }

    public static async Task<(bool Succeeded, string? Error)> InteractiveSignInDetailedAsync(
        Action<string>? onStatus = null,
        CancellationToken token = default,
        string? keychainService = null)
    {
        if (!IsCliInstalled)
            return (false, "未找到 xodus-cli 组件，请先完成环境配置。");

        if (!await SignInLock.WaitAsync(0, token))
            return (false, "已有正在进行的 Xodus 登录窗口，请先完成或关闭。");

        try
        {
            var service = string.IsNullOrWhiteSpace(keychainService) ? CurrentKeychainService : keychainService;
            EnsureExecutable(MacrockPaths.XodusCliBinary);
            // Clear any stale/incomplete entry so xodus-cli writes a fresh complete credential record.
            ClearKeychainCredentials(service);
            onStatus?.Invoke("请在弹出的微软登录窗口中完成 Xbox/Xodus 登录...");

            var psi = new ProcessStartInfo
            {
                FileName = MacrockPaths.XodusCliBinary,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("login");
            psi.Environment["XODUS_KEYCHAIN_SERVICE"] = service;
            psi.Environment["XODUS_LOG"] = "xodus_service=info";

            using var proc = Process.Start(psi);
            if (proc == null)
                return (false, "无法启动 xodus-cli 进程。");

            var drainOut = proc.StandardOutput.ReadToEndAsync(token);
            var drainErr = proc.StandardError.ReadToEndAsync(token);
            await proc.WaitForExitAsync(token);
            var stdOut = await drainOut;
            var stdErr = await drainErr;

            LogSanitizedCliOutput("stdout", stdOut);
            LogSanitizedCliOutput("stderr", stdErr);

            if (proc.ExitCode == 0)
            {
                bool isRunningService;
                lock (SyncLock)
                    isRunningService = XodusAccountSelection.CanReuseService(_runningKeychainService, service);
                if (isRunningService)
                    Stop();
                Console.WriteLine($"[xodus] xodus-cli 登录成功 (service={service})。");
                return (true, null);
            }

            var reason = string.IsNullOrWhiteSpace(stdErr) ? $"exit {proc.ExitCode}" : SanitizeCliSummary(stdErr);
            Console.WriteLine($"[xodus] xodus-cli 登录失败 ({reason})。");
            return (false, reason);
        }
        finally
        {
            SignInLock.Release();
        }
    }

    private static string SanitizeCliSummary(string output)
    {
        var safeLines = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.Contains("token", StringComparison.OrdinalIgnoreCase) &&
                        !l.Contains("secret", StringComparison.OrdinalIgnoreCase));
        var summary = string.Join(" | ", safeLines).Trim();
        return summary.Length > 400 ? summary[..400] + "..." : summary;
    }

    private static void LogSanitizedCliOutput(string streamName, string output)
    {
        if (string.IsNullOrWhiteSpace(output))
            return;

        var summary = SanitizeCliSummary(output);
        if (string.IsNullOrEmpty(summary))
            return;

        Console.WriteLine($"[xodus] xodus-cli {streamName}: {summary}");
    }

    public static void Stop()
    {
        Process? proc;
        string? socketPath;
        TcpListener? bridge;
        CancellationTokenSource? bridgeCts;
        lock (SyncLock)
        {
            proc = _serviceProcess;
            socketPath = _ownedSocketPath;
            bridge = _tcpBridge;
            bridgeCts = _tcpBridgeCts;
            _serviceProcess = null;
            _ownedSocketPath = null;
            _runningKeychainService = null;
            _tcpBridge = null;
            _tcpBridgeCts = null;
            _tcpBridgePort = 0;
        }

        if (bridgeCts != null)
        {
            try { bridgeCts.Cancel(); }
            catch { /* ignore */ }
            bridgeCts.Dispose();
        }

        if (bridge != null)
        {
            try { bridge.Stop(); }
            catch { /* ignore */ }
        }

        if (proc != null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
                // ignore
            }
            finally
            {
                proc.Dispose();
            }
        }

        // 兜底清理上一次启动器异常退出后残留的孤儿 xodus-service 进程，避免切换账号后仍连向旧会话
        try
        {
            var expectedPath = Path.GetFullPath(MacrockPaths.XodusServiceBinary);
            foreach (var orphan in Process.GetProcessesByName("xodus-service"))
            {
                try
                {
                    var fileName = orphan.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(fileName) &&
                        string.Equals(Path.GetFullPath(fileName), expectedPath, StringComparison.Ordinal))
                    {
                        orphan.Kill(entireProcessTree: false);
                        orphan.WaitForExit(3000);
                    }
                }
                catch
                {
                    // ignore
                }
                finally
                {
                    orphan.Dispose();
                }
            }
        }
        catch
        {
            // ignore
        }

        if (!string.IsNullOrEmpty(socketPath))
            TryDeleteFile(socketPath);
        TryDeleteFile(MacrockPaths.ManagedXodusSocket);
    }

    public static async Task InstallFromArchiveAsync(string tarGzPath, CancellationToken token = default)
    {
        if (!File.Exists(tarGzPath))
            throw new FileNotFoundException($"未找到安装包：{tarGzPath}", tarGzPath);

        var tmpDir = Path.Combine(MacrockPaths.RootDir, "tmp_xodus_pkg");
        try
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
            Directory.CreateDirectory(tmpDir);
            Directory.CreateDirectory(MacrockPaths.XodusDir);
            Directory.CreateDirectory(MacOSWineInstaller.Sys32Dir);

            await RunProcessAsync("/usr/bin/tar", ["-xzf", tarGzPath, "-C", tmpDir], token);

            var serviceSrc = Path.Combine(tmpDir, "xodus-service");
            var cliSrc = Path.Combine(tmpDir, "xodus-cli");
            var xgrSrc = Path.Combine(tmpDir, "xgameruntime.dll");

            if (!File.Exists(serviceSrc))
                throw new FileNotFoundException("安装包中未找到 xodus-service");
            if (!File.Exists(xgrSrc))
                throw new FileNotFoundException("安装包中未找到 xgameruntime.dll");

            Stop();

            File.Copy(serviceSrc, MacrockPaths.XodusServiceBinary, overwrite: true);
            EnsureExecutable(MacrockPaths.XodusServiceBinary);

            if (File.Exists(cliSrc))
            {
                File.Copy(cliSrc, MacrockPaths.XodusCliBinary, overwrite: true);
                EnsureExecutable(MacrockPaths.XodusCliBinary);
            }

            File.Copy(xgrSrc, Path.Combine(MacOSWineInstaller.Sys32Dir, "xgameruntime.dll"), overwrite: true);
            TryDeleteFile(Path.Combine(MacOSWineInstaller.Sys32Dir, "xgameruntime.dll.threading"));
            await File.WriteAllTextAsync(MacOSWineInstaller.XGameRuntimeFlavorPath, "macrock-xodus", token);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                try { Directory.Delete(tmpDir, recursive: true); }
                catch { /* ignore */ }
            }
        }
    }

    public static string? FindBundledXodusDir()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(baseDir, "..", "Resources", "xodus")),
            Path.Combine(baseDir, "xodus"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "needs")
        };

        foreach (var dir in candidates)
        {
            if (!Directory.Exists(dir))
                continue;

            var hasDll = File.Exists(Path.Combine(dir, "xgameruntime.dll"));
            var hasSvc = FindArchServiceBinary(dir) != null;
            if (hasDll && hasSvc)
                return dir;
        }

        return null;
    }

    public static async Task<bool> TryInstallFromBundleAsync(CancellationToken token = default)
    {
        var dir = FindBundledXodusDir();
        if (dir == null)
            return false;

        await InstallFromDirectoryAsync(dir, token);
        return true;
    }

    public static async Task InstallFromDirectoryAsync(string sourceDir, CancellationToken token = default)
    {
        if (!Directory.Exists(sourceDir))
            throw new DirectoryNotFoundException($"未找到 Xodus 组件目录：{sourceDir}");

        var serviceSrc = FindArchServiceBinary(sourceDir)
            ?? throw new FileNotFoundException($"目录 {sourceDir} 中未找到当前架构对应的 xodus-service");
        var xgrSrc = Path.Combine(sourceDir, "xgameruntime.dll");
        if (!File.Exists(xgrSrc))
            throw new FileNotFoundException($"目录 {sourceDir} 中未找到 xgameruntime.dll");
        var cliSrc = Path.Combine(sourceDir, "xodus-cli");

        Directory.CreateDirectory(MacrockPaths.XodusDir);
        Directory.CreateDirectory(MacOSWineInstaller.Sys32Dir);

        Stop();

        var serviceDst = MacrockPaths.XodusServiceBinary;
        File.Copy(serviceSrc, serviceDst, overwrite: true);
        EnsureExecutable(serviceDst);
        await TryAdHocSignAsync(serviceDst, "com.roundstudio.bedrockboot.xodus-service", token);

        if (File.Exists(cliSrc))
        {
            var cliDst = MacrockPaths.XodusCliBinary;
            File.Copy(cliSrc, cliDst, overwrite: true);
            EnsureExecutable(cliDst);
            await TryAdHocSignAsync(cliDst, "com.roundstudio.bedrockboot.xodus-cli", token);
        }

        var xgrDst = Path.Combine(MacOSWineInstaller.Sys32Dir, "xgameruntime.dll");
        var backupDst = Path.Combine(MacOSWineInstaller.Sys32Dir, "xgameruntime.dll.gdkproton.bak");
        if (File.Exists(xgrDst) && !File.Exists(backupDst) && !MacOSWineInstaller.IsMacrockXGameRuntimeInstalled)
            File.Copy(xgrDst, backupDst, overwrite: true);

        File.Copy(xgrSrc, xgrDst, overwrite: true);
        TryDeleteFile(Path.Combine(MacOSWineInstaller.Sys32Dir, "xgameruntime.dll.threading"));
        await File.WriteAllTextAsync(MacOSWineInstaller.XGameRuntimeFlavorPath, "macrock-xodus", token);
        Console.WriteLine($"[xodus] 已从 {sourceDir} 安装 Xodus 联机认证组件（{RuntimeInformation.OSArchitecture}）");
    }

    private static string? FindArchServiceBinary(string dir)
    {
        var archFile = RuntimeInformation.OSArchitecture == Architecture.Arm64
            ? "xodus-service-arm64"
            : "xodus-service-x86_64";

        var specific = Path.Combine(dir, archFile);
        if (File.Exists(specific))
            return specific;

        var generic = Path.Combine(dir, "xodus-service");
        return File.Exists(generic) ? generic : null;
    }

    private static async Task TryAdHocSignAsync(string path, string identifier, CancellationToken token)
    {
        try
        {
            await RunProcessAsync("/usr/bin/codesign", ["--force", "--sign", "-", "--identifier", identifier, path], token);
        }
        catch
        {
            // best-effort signing
        }
    }

    private static async Task<bool> ReceiveExactAsync(Socket socket, byte[] buffer, CancellationToken token)
    {
        var received = 0;
        while (received < buffer.Length)
        {
            var n = await socket.ReceiveAsync(buffer.AsMemory(received), SocketFlags.None, token);
            if (n <= 0)
                return false;
            received += n;
        }
        return true;
    }

    private static async Task PumpLinesAsync(StreamReader reader, string logPath, string sessionLogPrefix)
    {
        while (await reader.ReadLineAsync() is { } line)
            await AppendServiceLogLineAsync(logPath, sessionLogPrefix + line);
    }

    private static async Task AppendServiceLogLineAsync(string logPath, string line)
    {
        await LogWriteLock.WaitAsync();
        try
        {
            await File.AppendAllTextAsync(logPath, line + Environment.NewLine);
        }
        finally
        {
            LogWriteLock.Release();
        }
    }

    private static void EnsureExecutable(string path)
    {
        try
        {
            var mode = File.GetUnixFileMode(path);
            var desired = mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if (mode != desired)
                File.SetUnixFileMode(path, desired);
        }
        catch
        {
            // ignore
        }
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
            return;
        try { File.Delete(path); }
        catch { /* ignore */ }
    }

    private static async Task RunProcessAsync(string fileName, string[] args, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"无法启动 {fileName}");
        var outTask = proc.StandardOutput.ReadToEndAsync(token);
        var errTask = proc.StandardError.ReadToEndAsync(token);
        await proc.WaitForExitAsync(token);
        var err = await errTask;
        _ = await outTask;

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"{fileName} 退出码 {proc.ExitCode}: {err.Trim()}");
    }
}
