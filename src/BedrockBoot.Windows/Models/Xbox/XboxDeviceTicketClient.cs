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

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     Xbox Live 设备票据：向 login.live.com 注册设备、认证设备、把设备令牌换成
///     device.auth.xboxlive.com 接受的紧凑 RPS 票据。标题级 XSTS（在线状态的前提）要用这种票据。
///     <para>流程逐段移植自 Better Minecraft Bedrock Launcher 的 device_ticket 模块。</para>
/// </summary>
internal sealed class XboxDeviceTicketClient
{
    private readonly HttpClient _client;

    internal XboxDeviceTicketClient(HttpClient client) => _client = client;

    /// <summary>注册好的设备凭证。</summary>
    internal sealed class StoredDevice
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string SpLicenseBlock { get; set; } = string.Empty;
    }

    /// <summary>设备认证得到的旧式设备令牌：换 RPS 票据时要用。</summary>
    internal sealed class LegacyDeviceToken
    {
        public string TokenXml { get; set; } = string.Empty;
        public string ProofSecretBase64 { get; set; } = string.Empty;
        public string Expires { get; set; } = string.Empty;
    }

    /// <summary>令牌交换拿到的紧凑 RPS 票据（只记它属于哪台设备，用于缓存校验）。</summary>
    internal sealed class CachedTicket
    {
        public string Owner { get; set; } = string.Empty;
        public string Ticket { get; set; } = string.Empty;
    }

    // ------------------------------------------------------------------
    //  设备注册 / 认证 / 票据交换
    // ------------------------------------------------------------------

    /// <summary>用随机设备账号注册一台设备，返回设备凭证（含许可证）。</summary>
    internal async Task<StoredDevice> RegisterDeviceAsync(CancellationToken cancellationToken)
    {
        string username = "02" + RandomString(14);
        string password = RandomString(20);
        (byte[] v2, byte[] v4) = Clep.BuildChallenges();
        string body = XboxDeviceTicketXml.BuildDeviceAddRequest(username, password,
            XboxDeviceTicketXml.ClepComponents(v2, v4));
        string responseText = await PostTextAsync(
            XboxDeviceTicketXml.DeviceRegisterEndpoint, body, cancellationToken).ConfigureAwait(false);
        XmlElement document = XboxDeviceTicketXml.ParseXml(responseText);
        if (document.GetAttribute("Success") != "true")
            throw new InvalidDataException("Microsoft 设备注册未成功。");

        string? license = null;
        foreach (XmlNode node in document.GetElementsByTagName("*"))
        {
            if (node is XmlElement element && element.LocalName == "SPLicenseBlock")
            {
                license = element.InnerText.Trim();
                if (license.Length != 0) break;
            }
        }
        if (string.IsNullOrEmpty(license))
            throw new InvalidDataException("设备注册响应缺少 SPLicenseBlock。");
        return new StoredDevice { Username = username, Password = password, SpLicenseBlock = license };
    }

    /// <summary>用设备的 RSA 密钥做一次设备认证（RST/RSA），得到旧式设备令牌。</summary>
    internal async Task<LegacyDeviceToken> AuthenticateDeviceAsync(StoredDevice device, CancellationToken cancellationToken)
    {
        using RSA rsa = Clep.RsaPrivateFromBlob(Clep.SigningStateFromSpLicense(device.SpLicenseBlock).RsaKeyBlob());
        string envelope = XboxDeviceTicketXml.BuildRstEnvelope(new XboxDeviceTicketXml.RstEnvelopeInput
        {
            HostingApp = XboxDeviceTicketXml.DeviceAuthHostingApp,
            SsoFlags = string.Empty,
            Username = device.Username,
            Scope = XboxDeviceTicketXml.DeviceAuthScope,
            Hmac = false,
        });
        string signed = XboxDeviceTicketXml.SignEnvelope(envelope, rsa, null);
        string responseText = await PostTextAsync(XboxDeviceTicketXml.RstEndpoint, signed, cancellationToken).ConfigureAwait(false);
        XmlElement payload = XboxDeviceTicketXml.ExtractPayload(XboxDeviceTicketXml.ParseXml(responseText), null);
        return ParseIssuedToken(payload) as LegacyDeviceToken
               ?? throw new InvalidDataException("设备认证返回了 compact token 而非 legacy token。");
    }

    /// <summary>把旧式设备令牌换成紧凑的 RPS 设备票据（RST/HMAC）。</summary>
    internal async Task<string> ExchangeDeviceTicketAsync(LegacyDeviceToken token, CancellationToken cancellationToken)
    {
        byte[] secret = XboxDeviceTicketXml.DeriveHmacSecret(token.ProofSecretBase64);
        byte[] nonce = RandomNumberGenerator.GetBytes(32);
        string envelope = XboxDeviceTicketXml.BuildRstEnvelope(new XboxDeviceTicketXml.RstEnvelopeInput
        {
            HostingApp = XboxDeviceTicketXml.TokenExchangeHostingApp,
            SsoFlags = "SsoRestr",
            Username = null,
            EncryptedTokenXml = token.TokenXml,
            DerivedNonce = Convert.ToBase64String(nonce),
            Scope = XboxDeviceTicketXml.DeviceTokenScope,
            PolicyUri = XboxDeviceTicketXml.TokenBrokerPolicy,
            Hmac = true,
        });
        byte[] conversationKey = XboxDeviceTicketXml.DeriveConversationKey(secret, nonce);
        string signed = XboxDeviceTicketXml.SignEnvelope(envelope, null, conversationKey);
        string responseText = await PostTextAsync(XboxDeviceTicketXml.RstEndpoint, signed, cancellationToken).ConfigureAwait(false);
        XmlElement payload = XboxDeviceTicketXml.ExtractPayload(XboxDeviceTicketXml.ParseXml(responseText), secret);
        return ParseIssuedToken(payload) as string
               ?? throw new InvalidDataException("设备令牌交换返回了 legacy token 而非 compact token。");
    }

    // ------------------------------------------------------------------
    //  响应解析
    // ------------------------------------------------------------------

    /// <summary>服务端发回的令牌：旧式（加密 XML + 证明密钥）返回 <see cref="LegacyDeviceToken" />，紧凑令牌返回字符串。</summary>
    internal static object ParseIssuedToken(XmlElement payload)
    {
        XmlElement response = payload.LocalName == "RequestSecurityTokenResponse"
            ? payload
            : XboxDeviceTicketXml.FirstChildElement(payload, "RequestSecurityTokenResponse")
              ?? throw new InvalidDataException($"Xbox RST2 返回了意外的响应类型：{payload.LocalName}");

        string tokenType = XboxDeviceTicketXml.FirstChildElement(response, "TokenType")?.InnerText.Trim() ?? string.Empty;
        XmlElement requested = XboxDeviceTicketXml.FirstChildElement(response, "RequestedSecurityToken")
                               ?? throw new InvalidDataException("Xbox RST2 响应缺少 RequestedSecurityToken。");

        XmlElement? binary = FindFirst(requested, "BinarySecurityToken");
        if (binary is not null)
        {
            string token = binary.InnerText.Trim();
            if (token.Length == 0) throw new InvalidDataException("Xbox RST2 返回了空令牌。");
            return token;
        }

        XmlElement? encrypted = FindFirst(requested, "EncryptedData");
        if (encrypted is not null)
        {
            if (tokenType.Length != 0 && tokenType != "urn:passport:legacy")
                throw new InvalidDataException("Xbox RST2 返回了不支持的 token 类型。");
            string? proofSecret = null;
            XmlElement? proof = XboxDeviceTicketXml.FirstChildElement(response, "RequestedProofToken");
            if (proof is not null) proofSecret = FindFirst(proof, "BinarySecret")?.InnerText.Trim();
            if (string.IsNullOrEmpty(proofSecret))
                throw new InvalidDataException("Xbox RST2 响应缺少 BinarySecret。");
            string expires = string.Empty;
            XmlElement? lifetime = XboxDeviceTicketXml.FirstChildElement(response, "Lifetime");
            if (lifetime is not null) expires = FindFirst(lifetime, "Expires")?.InnerText.Trim() ?? string.Empty;
            return new LegacyDeviceToken
            {
                TokenXml = encrypted.OuterXml,
                ProofSecretBase64 = proofSecret,
                Expires = expires,
            };
        }
        throw new InvalidDataException("Xbox RST2 响应没有可用 token。");
    }

    private static XmlElement? FindFirst(XmlElement parent, string localName)
    {
        foreach (XmlNode node in parent.GetElementsByTagName("*"))
            if (node is XmlElement element && element.LocalName == localName) return element;
        return null;
    }

    // ------------------------------------------------------------------
    //  基础设施
    // ------------------------------------------------------------------

    private async Task<string> PostTextAsync(string url, string body, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("User-Agent", XboxDeviceTicketXml.LiveUserAgent);
        request.Content = new StringContent(body, new MediaTypeHeaderValue("application/soap+xml"));
        using HttpResponseMessage response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{url} 返回 HTTP {(int)response.StatusCode}。", null, response.StatusCode);
        return text;
    }

    private static string RandomString(int length)
    {
        const string charset = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        char[] output = new char[length];
        for (int index = 0; index < length; index++)
            output[index] = charset[RandomNumberGenerator.GetInt32(charset.Length)];
        return new string(output);
    }
}
