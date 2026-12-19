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
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BedrockBoot.Core.Models.Xbox;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     一次 Xbox 预认证的结果：设备、用户、各依赖方的令牌，加上签名用的设备身份。
///     <see cref="CreateSessionPayload"/> 把它们打包成游戏内 XUser 桥认得的会话载荷。
/// </summary>
public sealed class XboxPreauth : IDisposable
{
    public XboxProfile Profile { get; }
    public DeviceIdentity Identity { get; }
    public XboxToken Device { get; }
    public XboxToken User { get; }
    public XboxTokenWithClaims ProfileToken { get; }

    /// <summary>
    ///     标题级 XSTS 令牌（"设备票据 → 标题令牌 + 用户令牌"换来的，依赖方 http://xboxlive.com）。
    ///     在线状态等标题级服务只认这种令牌；拿不到时为 null，下发的 xbl_token 退回档案令牌。
    /// </summary>
    public XboxTokenWithClaims? TitleXsts { get; }

    public XboxTokenWithClaims? Achievements { get; }
    public XboxTokenWithClaims PlayFab { get; }
    public XboxTokenWithClaims Multiplayer { get; }
    public XboxTokenWithClaims Realms { get; }
    public XboxTokenWithClaims? Licensing { get; }

    private byte[]? _sessionPayload;

    public XboxPreauth(
        XboxProfile profile,
        DeviceIdentity identity,
        XboxToken device,
        XboxToken user,
        XboxTokenWithClaims profileToken,
        XboxTokenWithClaims? titleXsts,
        XboxTokenWithClaims? achievements,
        XboxTokenWithClaims playFab,
        XboxTokenWithClaims multiplayer,
        XboxTokenWithClaims realms,
        XboxTokenWithClaims? licensing)
    {
        Profile = profile;
        Identity = identity;
        Device = device;
        User = user;
        ProfileToken = profileToken;
        TitleXsts = titleXsts;
        Achievements = achievements;
        PlayFab = playFab;
        Multiplayer = multiplayer;
        Realms = realms;
        Licensing = licensing;
    }

    /// <summary>玩家在 Xbox 上的 gamertag（以档案令牌里的为准）。</summary>
    public string Gamertag => ProfileToken.Claims.Gamertag ?? Profile.Gamertag;

    /// <summary>
    ///     会话载荷（UTF-8 JSON），键名与 PreLoad.NET 内置桥的 XUserBridge.Ipc.cs 逐个对应。
    ///     同一个数组实例每次都返回同一份；<see cref="Dispose"/> 会把它清零。
    /// </summary>
    public byte[] CreateSessionPayload()
    {
        if (_sessionPayload is not null) return _sessionPayload;
        byte[] payload = BuildSessionPayload();
        _sessionPayload = payload;
        return payload;
    }

    /// <summary>
    ///     取出会话载荷并把清零责任交给调用方：之后 <see cref="Dispose"/> 不再动这份内存。
    /// </summary>
    public byte[] TakeSessionPayload()
    {
        byte[] payload = CreateSessionPayload();
        _sessionPayload = null;
        return payload;
    }

    private byte[] BuildSessionPayload()
    {
        // 与 BMCBL 的 WineGDK 预认证格式一致：xbl_token 用标题级 XSTS 令牌（没有就退回档案令牌），
        // 身份字段（XUID、gamertag 等）取档案令牌的声明。
        XboxTokenWithClaims xbl = TitleXsts ?? ProfileToken;
        XboxClaims claims = ProfileToken.Claims;
        byte[] privateBlob = Identity.ExportBcryptPrivateBlob();
        try
        {
            Dictionary<string, object?> value = new()
            {
                ["device_id"] = Identity.Id,
                ["ecc_private_blob_b64"] = Convert.ToBase64String(privateBlob),
                ["device_token"] = Device.Value,
                ["device_token_expiry"] = Device.NotAfter,
                ["user_token"] = User.Value,
                ["user_token_expiry"] = User.NotAfter,
                ["user_token_expiry_epoch"] = ExpiryEpoch(User.NotAfter).ToString(),
                ["xbl_token"] = xbl.Token.Value,
                ["xbl_token_expiry"] = xbl.Token.NotAfter,
                ["xbl_token_expiry_epoch"] = ExpiryEpoch(xbl.Token.NotAfter).ToString(),
                ["xbl_xuid"] = Required(claims.Xuid, "profile token XUID"),
                ["xbl_gamertag"] = Required(claims.Gamertag, "profile token gamertag"),
                ["xbl_age_group"] = claims.AgeGroup,
                ["xbl_uhs"] = Required(xbl.Claims.UserHash, "xbl token user hash"),
                ["xbl_modern_gamertag"] = claims.ModernGamertag,
                ["xbl_modern_gamertag_suffix"] = claims.ModernGamertagSuffix,
                ["xbl_unique_modern_gamertag"] = claims.UniqueModernGamertag,
                ["xbl_privileges"] = claims.Privileges,
                ["sisu_rp"] = XboxAuthClient.PlayFabRelyingParty,
                ["sisu_token"] = PlayFab.Token.Value,
                ["sisu_uhs"] = Required(PlayFab.Claims.UserHash, "PlayFab user hash"),
                ["sisu_expiry"] = PlayFab.Token.NotAfter,
                ["sisu_expiry_epoch"] = ExpiryEpoch(PlayFab.Token.NotAfter).ToString(),
                ["mp_rp"] = XboxAuthClient.MultiplayerRelyingParty,
                ["mp_token"] = Multiplayer.Token.Value,
                ["mp_uhs"] = Required(Multiplayer.Claims.UserHash, "Multiplayer user hash"),
                ["mp_expiry"] = Multiplayer.Token.NotAfter,
                ["mp_expiry_epoch"] = ExpiryEpoch(Multiplayer.Token.NotAfter).ToString(),
                ["realms_rp"] = XboxAuthClient.RealmsRelyingParty,
                ["realms_token"] = Realms.Token.Value,
                ["realms_uhs"] = Required(Realms.Claims.UserHash, "Realms user hash"),
                ["realms_expiry"] = Realms.Token.NotAfter,
                ["realms_expiry_epoch"] = ExpiryEpoch(Realms.Token.NotAfter).ToString(),
                ["obtained"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };

            // 与 BMCBL 一致：有标题级 XSTS 就拿它当成就令牌（两者都不能为 null 时才写）
            XboxTokenWithClaims? achievements = TitleXsts ?? Achievements;
            if (achievements is not null)
            {
                value["achievements_token"] = achievements.Token.Value;
                value["achievements_uhs"] = Required(achievements.Claims.UserHash, "Achievements user hash");
                value["achievements_expiry"] = achievements.Token.NotAfter;
                value["achievements_expiry_epoch"] = ExpiryEpoch(achievements.Token.NotAfter).ToString();
            }
            if (Licensing is not null)
            {
                value["lic_rp"] = XboxAuthClient.LicensingRelyingParty;
                value["lic_token"] = Licensing.Token.Value;
                value["lic_uhs"] = Required(Licensing.Claims.UserHash, "Licensing user hash");
                value["lic_expiry"] = Licensing.Token.NotAfter;
                value["lic_expiry_epoch"] = ExpiryEpoch(Licensing.Token.NotAfter).ToString();
            }
            return JsonSerializer.SerializeToUtf8Bytes(value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateBlob);
        }
    }

    private static long ExpiryEpoch(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUnixTimeSeconds();

    private static string Required(string? value, string name) =>
        string.IsNullOrEmpty(value) ? throw new InvalidDataException($"Xbox {name} 缺失。") : value;

    public void Dispose()
    {
        if (_sessionPayload is not null)
        {
            byte[] payload = Interlocked.Exchange(ref _sessionPayload, null)!;
            CryptographicOperations.ZeroMemory(payload);
        }
        Identity.Dispose();
    }
}

/// <summary>Xbox 认证链的阶段。只用来给任务项显示进度，不带任何令牌内容。</summary>
public enum XboxAuthStage
{
    /// <summary>生成设备身份与签名密钥</summary>
    Preparing,

    DeviceToken,
    UserToken,

    /// <summary>准备设备票据（设备注册 / 认证 / 换取 RPS 票据）</summary>
    DeviceTicket,

    /// <summary>申请 Minecraft 标题令牌（在线状态等标题级服务的前提）</summary>
    TitleToken,

    /// <summary>用设备票据、标题令牌、用户令牌换取标题级 XSTS 令牌</summary>
    XstsToken,

    Achievements,
    ProfileToken,
    PlayFab,
    Multiplayer,
    Realms,
    Licensing,

    /// <summary>拉取玩家资料（gamertag、头像）</summary>
    Profile,
}

/// <summary>认证链走到哪一步，以及这一步开始时的进度百分比。</summary>
public sealed record XboxAuthProgress(XboxAuthStage Stage, double Percent);

/// <summary>
///     Xbox 认证链：MSA 访问令牌 → 设备令牌 → 用户令牌 →（可选）XSTS → 各依赖方的 SISU 令牌 → 资料。
///     每个请求都带 P-256 Proof of Possession 签名。
/// </summary>
public sealed class XboxAuthClient : IDisposable
{
    private const string DeviceAuthEndpoint = "https://device.auth.xboxlive.com/device/authenticate";
    private const string UserAuthEndpoint = "https://user.auth.xboxlive.com/user/authenticate";
    private const string XstsEndpoint = "https://xsts.auth.xboxlive.com/xsts/authorize";
    private const string TitleAuthEndpoint = "https://title.auth.xboxlive.com/title/authenticate";
    private const string SisuEndpoint = "https://sisu.xboxlive.com/authorize";
    private const string ProfileEndpoint = "https://profile.xboxlive.com/users/batch/profile/settings";
    private const string ProfileRelyingParty = "http://xboxlive.com";

    /// <summary>SISU 的 AppId：BMCBL 在 Windows 上用同一个客户端 ID 申请各依赖方令牌</summary>
    private const string SisuAppId = "00000000402b5328";

    public const string PlayFabRelyingParty = "https://b980a380.minecraft.playfabapi.com/";
    public const string MultiplayerRelyingParty = "https://multiplayer.minecraft.net/";
    public const string RealmsRelyingParty = "https://pocket.realms.minecraft.net/";
    public const string LicensingRelyingParty = "http://licensing.xboxlive.com";
    private const ulong WindowsFileTimeEpochOffsetSeconds = 11_644_473_600;

    private readonly HttpClient _client = new()
    {
        Timeout = TimeSpan.FromSeconds(30),
        DefaultRequestVersion = System.Net.HttpVersion.Version20,
    };

    /// <summary>
    ///     完成整条认证链。<paramref name="identity"/> 的所有权转移给返回值（失败时由调用方释放）。
    ///     成就与授权（Licensing）两类令牌拿不到只记日志，不视为失败。
    ///     <paramref name="progress"/> 在每一步发出请求前收到阶段和百分比，供任务项显示。
    /// </summary>
    public async Task<XboxPreauth> AuthenticateAsync(
        string msaAccessToken,
        DeviceIdentity identity,
        IProgress<XboxAuthProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(msaAccessToken))
            throw new InvalidDataException("Microsoft 账户缺少访问令牌（access_token）。");

        void Report(XboxAuthStage stage, double percent) => progress?.Report(new XboxAuthProgress(stage, percent));

        Report(XboxAuthStage.Preparing, 2);
        Dictionary<string, string> proofKey = identity.CreateProofKey();

        Report(XboxAuthStage.DeviceToken, 8);
        XboxToken device = TokenFromResponse(await PostSignedJsonAsync<XboxTokenResponse>(
            identity,
            DeviceAuthEndpoint,
            string.Empty,
            new
            {
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT",
                Properties = new
                {
                    AuthMethod = "ProofOfPossession",
                    Id = identity.Id,
                    DeviceType = "Win32",
                    Version = "10.0.22631",
                    ProofKey = proofKey,
                },
            },
            "device-auth",
            cancellationToken).ConfigureAwait(false));

        Report(XboxAuthStage.UserToken, 22);
        XboxToken user = TokenFromResponse(await PostSignedJsonAsync<XboxTokenResponse>(
            identity,
            UserAuthEndpoint,
            string.Empty,
            new
            {
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT",
                Properties = new
                {
                    AuthMethod = "RPS",
                    SiteName = "user.auth.xboxlive.com",
                    RpsTicket = $"t={msaAccessToken}",
                },
            },
            "user-auth",
            cancellationToken).ConfigureAwait(false));

        // ---- 标题级 XSTS（在线状态的前提），与 BMCBL 的 acquire_title_scoped_xsts 一致 ----
        // 先拿设备票据（设备注册 / 认证 / 换 RPS 票据），再用它换 RPS 设备令牌、申请 Minecraft 标题令牌，
        // 最后用"设备令牌 + 标题令牌 + 用户令牌"换 XSTS。任何一步失败都退回档案令牌，不影响登录。
        XboxTokenWithClaims? titleXsts = null;
        Report(XboxAuthStage.DeviceTicket, 28);
        try
        {
            string deviceRpsTicket = await XboxDeviceTicketStore.GetRpsTicketAsync(_client, cancellationToken).ConfigureAwait(false);
            Report(XboxAuthStage.TitleToken, 36);
            titleXsts = await AcquireTitleScopedXstsAsync(identity, proofKey, user, deviceRpsTicket, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Console.WriteLine($@"警告：Minecraft 标题级 XSTS 获取失败，回退到 Xbox 档案令牌：{exception.Message}");
        }
        if (titleXsts is not null)
            Console.WriteLine(@"Xbox 标题级 XSTS 已获取（在线状态）");

        XboxTokenWithClaims? achievements = null;
        if (titleXsts is null)
        {
            Report(XboxAuthStage.Achievements, 46);
            try { achievements = await XstsAsync(identity, user, ProfileRelyingParty, "xsts-achievements", cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) { Console.WriteLine($@"警告：Achievements token 不可用：{exception.Message}"); }
        }

        Report(XboxAuthStage.ProfileToken, 52);
        XboxTokenWithClaims profileToken = await SisuAsync(identity, msaAccessToken, device, proofKey, ProfileRelyingParty, "sisu-profile", cancellationToken).ConfigureAwait(false);
        Report(XboxAuthStage.PlayFab, 60);
        XboxTokenWithClaims playFab = await SisuAsync(identity, msaAccessToken, device, proofKey, PlayFabRelyingParty, "sisu-playfab", cancellationToken).ConfigureAwait(false);
        Report(XboxAuthStage.Multiplayer, 68);
        XboxTokenWithClaims multiplayer = await SisuAsync(identity, msaAccessToken, device, proofKey, MultiplayerRelyingParty, "sisu-multiplayer", cancellationToken).ConfigureAwait(false);
        Report(XboxAuthStage.Realms, 76);
        XboxTokenWithClaims realms = await SisuAsync(identity, msaAccessToken, device, proofKey, RealmsRelyingParty, "sisu-realms", cancellationToken).ConfigureAwait(false);
        XboxTokenWithClaims? licensing = null;
        Report(XboxAuthStage.Licensing, 84);
        try { licensing = await SisuAsync(identity, msaAccessToken, device, proofKey, LicensingRelyingParty, "sisu-licensing", cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) { Console.WriteLine($@"警告：Licensing token 不可用：{exception.Message}"); }

        string xuid = Required(profileToken.Claims.Xuid, "profile token XUID");
        Report(XboxAuthStage.Profile, 92);
        XboxProfile profile = await FetchProfileAsync(identity, xuid, profileToken, cancellationToken).ConfigureAwait(false);
        return new XboxPreauth(profile, identity, device, user, profileToken, titleXsts, achievements, playFab, multiplayer, realms, licensing);
    }

    /// <summary>
    ///     标题级 XSTS：RPS 设备令牌（用设备票据换）→ Minecraft 标题令牌（title.auth.xboxlive.com，
    ///     TitleId 896928775）→ XSTS（"设备令牌 + 标题令牌 + 用户令牌"）。逐段对照 BMCBL。
    /// </summary>
    private async Task<XboxTokenWithClaims> AcquireTitleScopedXstsAsync(
        DeviceIdentity identity,
        Dictionary<string, string> proofKey,
        XboxToken user,
        string deviceRpsTicket,
        CancellationToken cancellationToken)
    {
        const ulong MinecraftTitleId = 896928775;

        XboxTokenResponse rpsDeviceResponse = await PostSignedJsonAsync<XboxTokenResponse>(
            identity,
            DeviceAuthEndpoint,
            string.Empty,
            new
            {
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT",
                Properties = new
                {
                    AuthMethod = "RPS",
                    RpsTicket = deviceRpsTicket,
                    SiteName = "user.auth.xboxlive.com",
                    Version = "10.0.22631",
                    ProofKey = proofKey,
                },
            },
            "device-auth-rps",
            cancellationToken).ConfigureAwait(false);
        XboxToken rpsDevice = TokenFromResponse(rpsDeviceResponse);

        XboxTokenResponse titleResponse = await PostSignedJsonAsync<XboxTokenResponse>(
            identity,
            TitleAuthEndpoint,
            string.Empty,
            new
            {
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT",
                Properties = new
                {
                    DeviceToken = rpsDevice.Value,
                    ProofKey = proofKey,
                    TitleId = MinecraftTitleId,
                },
            },
            "title-auth",
            cancellationToken).ConfigureAwait(false);
        if (ReadTitleId(titleResponse) != MinecraftTitleId)
            throw new InvalidDataException("Xbox TitleToken 不属于 Minecraft title。");
        XboxToken title = TokenFromResponse(titleResponse);

        XboxTokenWithClaims xsts = await XstsAsync(identity, rpsDevice, title, user, ProfileRelyingParty, "xsts-title-profile", cancellationToken).ConfigureAwait(false);
        if (xsts.Claims.UserHash is null)
            throw new InvalidDataException("Xbox XSTS 缺少用户哈希。");
        if (!DateTimeOffset.TryParse(xsts.Token.NotAfter, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
            throw new InvalidDataException("Xbox XSTS 的过期时间无效。");
        return xsts;
    }

    private static ulong? ReadTitleId(XboxTokenResponse response)
    {
        if (response.DisplayClaims.Xti is null || !response.DisplayClaims.Xti.TryGetValue("tid", out JsonElement value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out ulong number)) return number;
        if (value.ValueKind == JsonValueKind.String && ulong.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out number))
            return number;
        return null;
    }

    private async Task<XboxTokenWithClaims> XstsAsync(
        DeviceIdentity identity,
        XboxToken device,
        XboxToken title,
        XboxToken user,
        string relyingParty,
        string stage,
        CancellationToken cancellationToken)
    {
        XboxTokenResponse response = await PostSignedJsonAsync<XboxTokenResponse>(
            identity,
            XstsEndpoint,
            string.Empty,
            new
            {
                RelyingParty = relyingParty,
                TokenType = "JWT",
                Properties = new { DeviceToken = device.Value, TitleToken = title.Value, SandboxId = "RETAIL", UserTokens = new[] { user.Value } },
            },
            stage,
            cancellationToken).ConfigureAwait(false);
        return TokenWithClaims(response);
    }

    private async Task<XboxTokenWithClaims> XstsAsync(DeviceIdentity identity, XboxToken user, string relyingParty, string stage, CancellationToken cancellationToken)
    {
        XboxTokenResponse response = await PostSignedJsonAsync<XboxTokenResponse>(
            identity,
            XstsEndpoint,
            string.Empty,
            new
            {
                RelyingParty = relyingParty,
                TokenType = "JWT",
                Properties = new { SandboxId = "RETAIL", UserTokens = new[] { user.Value } },
            },
            stage,
            cancellationToken).ConfigureAwait(false);
        return TokenWithClaims(response);
    }

    private async Task<XboxTokenWithClaims> SisuAsync(
        DeviceIdentity identity,
        string msaAccessToken,
        XboxToken device,
        Dictionary<string, string> proofKey,
        string relyingParty,
        string stage,
        CancellationToken cancellationToken)
    {
        XboxSisuResponse response = await PostSignedJsonAsync<XboxSisuResponse>(
            identity,
            SisuEndpoint,
            string.Empty,
            new
            {
                AccessToken = $"t={msaAccessToken}",
                AppId = SisuAppId,
                deviceToken = device.Value,
                Sandbox = "RETAIL",
                UseModernGamertag = true,
                SiteName = "user.auth.xboxlive.com",
                RelyingParty = relyingParty,
                OfferTermsAcceptance = true,
                AcceptOffers = true,
                ProofKey = proofKey,
            },
            stage,
            cancellationToken).ConfigureAwait(false);
        return TokenWithClaims(response.AuthorizationToken);
    }

    private async Task<XboxProfile> FetchProfileAsync(DeviceIdentity identity, string xuid, XboxTokenWithClaims token, CancellationToken cancellationToken)
    {
        string userHash = Required(token.Claims.UserHash, "profile token user hash");
        string authorization = $"XBL3.0 x={userHash};{token.Token.Value}";
        XboxProfileResponse response = await PostSignedJsonAsync<XboxProfileResponse>(
            identity,
            ProfileEndpoint,
            authorization,
            new
            {
                userIds = new[] { xuid },
                settings = new[] { "GameDisplayName", "GameDisplayPicRaw", "Gamerscore", "Gamertag" },
            },
            "xbox-profile",
            cancellationToken).ConfigureAwait(false);
        XboxProfileUser user = response.ProfileUsers.FirstOrDefault(candidate => candidate.Id == xuid)
            ?? throw new InvalidDataException("Xbox Profile API 未返回当前用户。");
        Dictionary<string, string> settings = user.Settings.ToDictionary(item => item.Id, item => item.Value, StringComparer.Ordinal);
        string? profileGamertag = settings.GetValueOrDefault("Gamertag");
        string gamertag = !string.IsNullOrEmpty(profileGamertag)
            ? profileGamertag
            : token.Claims.Gamertag ?? throw new InvalidDataException("Xbox Profile API 缺少 gamertag。");
        string? profileDisplayName = settings.GetValueOrDefault("GameDisplayName");
        string displayName = !string.IsNullOrEmpty(profileDisplayName) ? profileDisplayName : gamertag;
        string? avatar = settings.GetValueOrDefault("GameDisplayPicRaw");
        if (avatar is not null && !avatar.StartsWith("https://", StringComparison.Ordinal))
        {
            avatar = null;
        }
        else if (avatar is not null && !avatar.Contains("&format=", StringComparison.Ordinal))
        {
            avatar += "&format=png&w=208&h=208";
        }
        return new XboxProfile(xuid, gamertag, displayName, settings.GetValueOrDefault("Gamerscore"), avatar);
    }

    private async Task<T> PostSignedJsonAsync<T>(
        DeviceIdentity identity,
        string endpoint,
        string authorization,
        object body,
        string stage,
        CancellationToken cancellationToken)
    {
        byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body);
        try
        {
            Uri url = new(endpoint, UriKind.Absolute);
            string target = string.IsNullOrEmpty(url.Query) ? url.AbsolutePath : url.AbsolutePath + url.Query;
            string signature = SignatureHeader(identity, "POST", target, authorization, bodyBytes);
            using HttpRequestMessage request = new(HttpMethod.Post, url);
            request.Headers.UserAgent.ParseAdd("XAL Xbox Live Game (Windows; SDK; 1.0.0.0)");
            request.Headers.TryAddWithoutValidation("x-xbl-contract-version", stage == "xbox-profile" ? "2" : "1");
            request.Headers.TryAddWithoutValidation("Signature", signature);
            if (authorization.Length != 0) request.Headers.TryAddWithoutValidation("Authorization", authorization);
            request.Content = new ByteArrayContent(bodyBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using HttpResponseMessage response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            byte[] responseBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!response.IsSuccessStatusCode)
                {
                    // 响应正文里可能有与令牌相关的字段，只取 XErr 码，不落正文
                    throw new InvalidOperationException($"{stage} 返回 HTTP {(int)response.StatusCode}，XErr={ReadXboxError(responseBytes)?.ToString() ?? "unknown"}。");
                }
                return JsonSerializer.Deserialize<T>(responseBytes) ?? throw new InvalidDataException($"{stage} 返回空 JSON。");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(responseBytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bodyBytes);
        }
    }

    private static string SignatureHeader(DeviceIdentity identity, string method, string target, string authorization, byte[] body)
    {
        ulong seconds = (ulong)Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        ulong timestamp = checked((seconds + WindowsFileTimeEpochOffsetSeconds) * 10_000_000);
        byte[] methodBytes = Encoding.ASCII.GetBytes(method);
        byte[] targetBytes = Encoding.ASCII.GetBytes(target);
        byte[] authorizationBytes = Encoding.ASCII.GetBytes(authorization);
        byte[] signed = new byte[4 + 1 + 8 + 1 + methodBytes.Length + 1 + targetBytes.Length + 1 + authorizationBytes.Length + 1 + body.Length + 1];
        int offset = 0;
        BinaryPrimitives.WriteUInt32BigEndian(signed.AsSpan(offset, 4), 1); offset += 4; signed[offset++] = 0;
        BinaryPrimitives.WriteUInt64BigEndian(signed.AsSpan(offset, 8), timestamp); offset += 8; signed[offset++] = 0;
        methodBytes.CopyTo(signed, offset); offset += methodBytes.Length; signed[offset++] = 0;
        targetBytes.CopyTo(signed, offset); offset += targetBytes.Length; signed[offset++] = 0;
        authorizationBytes.CopyTo(signed, offset); offset += authorizationBytes.Length; signed[offset++] = 0;
        body.CopyTo(signed, offset); offset += body.Length; signed[offset] = 0;
        try
        {
            byte[] signature = identity.SignP1363(signed);
            try
            {
                byte[] header = new byte[76];
                BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), 1);
                BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(4, 8), timestamp);
                signature.CopyTo(header, 12);
                try { return Convert.ToBase64String(header); }
                finally { CryptographicOperations.ZeroMemory(header); }
            }
            finally { CryptographicOperations.ZeroMemory(signature); }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signed);
            CryptographicOperations.ZeroMemory(methodBytes);
            CryptographicOperations.ZeroMemory(targetBytes);
            CryptographicOperations.ZeroMemory(authorizationBytes);
        }
    }

    private static XboxToken TokenFromResponse(XboxTokenResponse response)
    {
        if (string.IsNullOrEmpty(response.Token)) throw new InvalidDataException("Xbox 服务响应缺少 token。");
        if (string.IsNullOrEmpty(response.NotAfter)) throw new InvalidDataException("Xbox 服务响应缺少过期时间。");
        return new XboxToken(response.Token, response.NotAfter);
    }

    private static XboxTokenWithClaims TokenWithClaims(XboxTokenResponse response) => new(TokenFromResponse(response), ClaimsFromDisplay(response.DisplayClaims));

    private static XboxClaims ClaimsFromDisplay(XboxDisplayClaims display)
    {
        Dictionary<string, JsonElement>? values = display.Xui.FirstOrDefault();
        string? Read(string name) => values is not null && values.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
        return new XboxClaims(Read("xid"), Read("gtg"), Read("uhs"), Read("agg"), Read("mgt"), Read("mgs"), Read("umg"), NormalizePrivileges(Read("prv")));
    }

    private static string? NormalizePrivileges(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        uint[] privileges = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(part => part.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(part => uint.TryParse(part, out uint parsed) ? (uint?)parsed : null)
            .Where(parsed => parsed.HasValue)
            .Select(parsed => parsed!.Value)
            .Distinct()
            .Order()
            .ToArray();
        return privileges.Length == 0 ? null : string.Join(' ', privileges);
    }

    private static ulong? ReadXboxError(byte[] payload)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(payload);
            foreach (string name in new[] { "XErr", "xerr", "XErrCode" })
            {
                if (!json.RootElement.TryGetProperty(name, out JsonElement value)) continue;
                if (value.TryGetUInt64(out ulong number)) return number;
                string? text = value.GetString();
                if (text is null) continue;
                if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(text[2..], NumberStyles.HexNumber, null, out number)) return number;
                if (ulong.TryParse(text, out number)) return number;
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static string Required(string? value, string name) => string.IsNullOrEmpty(value) ? throw new InvalidDataException($"Xbox {name} 缺失。") : value;

    public void Dispose() => _client.Dispose();
}
