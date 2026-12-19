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
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     Xbox Live 设备票据的 WS-Trust 层：RST 信封模板、XML-DSig 签名（独占规范化 + RSA/HMAC-SHA256）、
///     加密响应的解密与响应解析。
///     <para>
///     信封与调用顺序逐条移植自 Better Minecraft Bedrock Launcher 的
///     <c>device_ticket/xbox_live.rs</c>；签名由 .NET 的 <see cref="SignedXml" /> 生成。
///     </para>
/// </summary>
internal static class XboxDeviceTicketXml
{
    internal const string RstEndpoint = "https://login.live.com/RST2.srf";
    internal const string DeviceRegisterEndpoint = "https://login.live.com/ppsecure/deviceaddcredential.srf";

    internal const string LiveUserAgent =
        "MSAWindows/55 (OS 10.0.26100.0.0 ge_release; IDK 10.0.26100.5074 ge_release; Cfg 16.000.29325.00; Test 0)";

    internal const string DeviceAuthHostingApp = "{DF60E2DF-88AD-4526-AE21-83D130EF0F68}";
    internal const string TokenExchangeHostingApp = "{28C08266-F973-4AE6-FFE4-409B249F138F}";
    internal const string DeviceAuthScope = "http://Passport.NET/tb";
    internal const string DeviceTokenScope = "service::user.auth.xboxlive.com::MBI_SSL";
    internal const string TokenBrokerPolicy = "TOKEN_BROKER";
    internal const string HmacKeyLabel = "WS-SecureConversationWS-SecureConversation";

    private const string XmlHeader = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>";
    private const string ExcC14N = "http://www.w3.org/2001/10/xml-exc-c14n#";
    private const string RsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    private const string HmacSha256 = "http://www.w3.org/2001/04/xmldsig-more#hmac-sha256";
    private const string DigestSha256 = "http://www.w3.org/2001/04/xmlenc#sha256";
    private const string DsigNamespace = "http://www.w3.org/2000/09/xmldsig#";
    private const string WsseNamespace = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    /// <summary>设备注册请求体里的 CLEP 组件。8196/8197 是 v2/v4 挑战。</summary>
    internal static string ClepComponents(byte[] v2, byte[] v4) =>
        "<Component name=\"4113\">AA==</Component>" +
        "<Component name=\"4101\" error=\"-2147024894\"></Component>" +
        $"<Component name=\"8196\">{Convert.ToBase64String(v2)}</Component>" +
        $"<Component name=\"8197\">{Convert.ToBase64String(v4)}</Component>" +
        "<Component name=\"4145\">AQAAAA==</Component>" +
        "<Component name=\"4160\" error=\"-2147024894\"></Component>" +
        "<Component name=\"4161\" error=\"-2147024894\"></Component>";

    /// <summary>设备注册请求体（deviceaddcredential.srf）。</summary>
    internal static string BuildDeviceAddRequest(string username, string password, string components) =>
        XmlHeader +
        "<DeviceAddRequest><ClientInfo name=\"IDCRL\" version=\"1.0\"><BinaryVersion>55</BinaryVersion></ClientInfo>" +
        $"<Authentication><Membername>{XmlEscape(username)}</Membername><Password>{XmlEscape(password)}</Password></Authentication>" +
        $"<DeviceInfo Id=\"DeviceInfo\">{components}</DeviceInfo></DeviceAddRequest>";

    /// <summary>RST 请求的输入。</summary>
    internal sealed class RstEnvelopeInput
    {
        internal required string HostingApp { get; init; }
        internal required string SsoFlags { get; init; }
        internal string? Username { get; init; }
        internal string? EncryptedTokenXml { get; init; }
        internal string? DerivedNonce { get; init; }
        internal required string Scope { get; init; }
        internal string? PolicyUri { get; init; }
        internal required bool Hmac { get; init; }
    }

    private static string SignatureReference(string uri) =>
        $"<Reference URI=\"{uri}\"><Transforms><Transform Algorithm=\"{ExcC14N}\"></Transform></Transforms>" +
        $"<DigestMethod Algorithm=\"{DigestSha256}\"></DigestMethod><DigestValue></DigestValue></Reference>";

    /// <summary>RST 信封模板（Signature 里的摘要与签名为空，由 <see cref="SignEnvelope" /> 填入）。</summary>
    internal static string BuildRstEnvelope(RstEnvelopeInput input)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string created = XmlTime(now);
        string expires = XmlTime(now.AddMinutes(5));
        string usernameToken = input.Username is null
            ? string.Empty
            : $"<wsse:UsernameToken wsu:Id=\"devicesoftware\"><wsse:Username>{XmlEscape(input.Username)}</wsse:Username></wsse:UsernameToken>";
        string encryptedData = input.EncryptedTokenXml ?? string.Empty;
        string derivedKeyToken = input.DerivedNonce is null
            ? string.Empty
            : "<wssc:DerivedKeyToken wsu:Id=\"SignKey\" Algorithm=\"urn:liveid:SP800108_CTR_HMAC_SHA256_DOUBLEDERIVED\">" +
              "<wsse:RequestedTokenReference><wsse:KeyIdentifier ValueType=\"http://docs.oasis-open.org/wss/2004/XX/oasis-2004XX-wss-saml-token-profile-1.0#SAMLAssertionID\"></wsse:KeyIdentifier>" +
              "<wsse:Reference URI=\"\"></wsse:Reference></wsse:RequestedTokenReference>" +
              $"<wssc:Nonce>{input.DerivedNonce}</wssc:Nonce></wssc:DerivedKeyToken>";
        string signatureMethod = input.Hmac ? HmacSha256 : RsaSha256;
        // RSA 用设备密钥签名，KeyInfo 留空；HMAC 的密钥由响应头里的 DerivedKeyToken 给出，需要引用它
        string keyInfo = input.Hmac
            ? "<KeyInfo><wsse:SecurityTokenReference><wsse:Reference URI=\"#SignKey\"></wsse:Reference></wsse:SecurityTokenReference></KeyInfo>"
            : string.Empty;
        string policyReference = input.PolicyUri is null
            ? string.Empty
            : $"<wsp:PolicyReference URI=\"{XmlEscape(input.PolicyUri)}\"></wsp:PolicyReference>";
        string references = SignatureReference("#RST0") + SignatureReference("#Timestamp") + SignatureReference("#PPAuthInfo");

        return XmlHeader +
               "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:ps=\"http://schemas.microsoft.com/Passport/SoapServices/PPCRL\" xmlns:wsse=\"http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd\" xmlns:saml=\"urn:oasis:names:tc:SAML:1.0:assertion\" xmlns:wsp=\"http://schemas.xmlsoap.org/ws/2004/09/policy\" xmlns:wsu=\"http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd\" xmlns:wsa=\"http://www.w3.org/2005/08/addressing\" xmlns:wssc=\"http://schemas.xmlsoap.org/ws/2005/02/sc\" xmlns:wst=\"http://schemas.xmlsoap.org/ws/2005/02/trust\">" +
               "<s:Header>" +
               "<wsa:Action s:mustUnderstand=\"1\">http://schemas.xmlsoap.org/ws/2005/02/trust/RST/Issue</wsa:Action>" +
               "<wsa:To s:mustUnderstand=\"1\">https://login.live.com:443/RST2.srf</wsa:To>" +
               $"<wsa:MessageID>{now.ToUnixTimeSeconds()}</wsa:MessageID>" +
               "<ps:AuthInfo xmlns:ps=\"http://schemas.microsoft.com/Passport/SoapServices/PPCRL\" Id=\"PPAuthInfo\">" +
               $"<ps:SSOFlags>{XmlEscape(input.SsoFlags)}</ps:SSOFlags>" +
               $"<ps:HostingApp>{XmlEscape(input.HostingApp)}</ps:HostingApp>" +
               "<ps:BinaryVersion>55</ps:BinaryVersion><ps:UIVersion>1</ps:UIVersion><ps:InlineUX>TokenBroker</ps:InlineUX><ps:IsAdmin>1</ps:IsAdmin>" +
               "<ps:Cookies></ps:Cookies><ps:RequestParams>AQAAAAIAAABsYwQAAAAxMDMz</ps:RequestParams>" +
               "<ps:WindowsClientString>b4d/QB7Zy5pjUAY9ByQ1echTyTITx6ZCErOEztuIVtw=</ps:WindowsClientString>" +
               "<ps:LicenseSignatureKeyVersion>2</ps:LicenseSignatureKeyVersion><ps:ClientCapabilities>1</ps:ClientCapabilities></ps:AuthInfo>" +
               "<wsse:Security>" +
               usernameToken +
               encryptedData +
               derivedKeyToken +
               $"<wsu:Timestamp wsu:Id=\"Timestamp\"><wsu:Created>{created}</wsu:Created><wsu:Expires>{expires}</wsu:Expires></wsu:Timestamp>" +
               $"<Signature xmlns=\"{DsigNamespace}\"><SignedInfo><CanonicalizationMethod Algorithm=\"{ExcC14N}\"></CanonicalizationMethod>" +
               $"<SignatureMethod Algorithm=\"{signatureMethod}\"></SignatureMethod>{references}</SignedInfo><SignatureValue></SignatureValue>{keyInfo}</Signature>" +
               "</wsse:Security>" +
               "</s:Header>" +
               "<s:Body>" +
               "<wst:RequestSecurityToken Id=\"RST0\"><wst:RequestType>http://schemas.xmlsoap.org/ws/2005/02/trust/Issue</wst:RequestType>" +
               $"<wsp:AppliesTo><wsa:EndpointReference><wsa:Address>{XmlEscape(input.Scope)}</wsa:Address></wsa:EndpointReference></wsp:AppliesTo>" +
               policyReference +
               "</wst:RequestSecurityToken>" +
               "</s:Body></s:Envelope>";
    }

    /// <summary>
    ///     对信封模板做 XML-DSig 签名，返回完整信封。
    ///     RSA：设备密钥；HMAC：由 proof secret 与请求 nonce 派生会话密钥，并在 KeyInfo 里引用它。
    /// </summary>
    internal static string SignEnvelope(string envelope, RSA? rsa, byte[]? hmacKey)
    {
        XmlDocument document = new() { PreserveWhitespace = true };
        document.LoadXml(envelope);

        SignedXmlWithIds signedXml = new(document);
        signedXml.SignedInfo!.CanonicalizationMethod = ExcC14N;
        signedXml.SignedInfo.SignatureMethod = rsa is not null ? RsaSha256 : HmacSha256;
        signedXml.SignedInfo.References.Clear();
        foreach (string uri in new[] { "#RST0", "#Timestamp", "#PPAuthInfo" })
        {
            Reference reference = new(uri) { DigestMethod = DigestSha256 };
            reference.AddTransform(new XmlDsigExcC14NTransform());
            signedXml.AddReference(reference);
        }

        if (rsa is not null)
        {
            signedXml.SigningKey = rsa;
            signedXml.ComputeSignature();
        }
        else if (hmacKey is not null)
        {
            using HMACSHA256 hmac = new(hmacKey);
            signedXml.ComputeSignature(hmac);
        }
        else throw new ArgumentException("缺少签名密钥。");

        XmlElement signature = signedXml.GetXml();
        if (rsa is null)
        {
            // 补上 KeyInfo（HMAC 用），它不参与 SignedInfo 的签名
            XmlElement keyInfo = document.CreateElement("KeyInfo", DsigNamespace);
            XmlElement securityTokenReference = document.CreateElement("wsse", "SecurityTokenReference", WsseNamespace);
            XmlElement keyReference = document.CreateElement("wsse", "Reference", WsseNamespace);
            keyReference.SetAttribute("URI", "#SignKey");
            securityTokenReference.AppendChild(keyReference);
            keyInfo.AppendChild(securityTokenReference);
            signature.AppendChild(document.ImportNode(keyInfo, true));
        }

        XmlElement? placeholder = FindSignaturePlaceholder(document);
        if (placeholder is null) throw new InvalidDataException("RST 信封缺少 Signature 占位元素。");
        placeholder.ParentNode!.ReplaceChild(document.ImportNode(signature, true), placeholder);

        return XmlHeader + document.DocumentElement!.OuterXml;
    }

    private static XmlElement? FindSignaturePlaceholder(XmlDocument document)
    {
        foreach (XmlElement element in document.GetElementsByTagName("Signature", DsigNamespace))
            return element;
        return null;
    }

    /// <summary>服务端响应：取出 Body 里的载荷（加密体用会话密钥解密）。</summary>
    internal static XmlElement ExtractPayload(XmlElement envelope, byte[]? clepSecret)
    {
        XmlElement? header = FirstChildElement(envelope, "Header");
        XmlElement? body = FirstChildElement(envelope, "Body");
        if (header is null) throw new InvalidDataException("Xbox SOAP 响应缺少 Header。");
        if (body is null) throw new InvalidDataException("Xbox SOAP 响应缺少 Body。");
        XmlElement? payload = null;
        foreach (XmlNode node in body.ChildNodes)
            if (node is XmlElement element) { payload = element; break; }
        if (payload is null) throw new InvalidDataException("Xbox SOAP 响应 Body 为空。");

        if (payload.LocalName is "Fault" or "ExtFault")
            throw new InvalidDataException("Xbox RST2 返回故障。");
        if (payload.LocalName == "EncryptedData")
            return DecryptSoapBody(payload, header, clepSecret ?? throw new InvalidDataException("响应需要密钥但当前流程没有。"));
        return payload;
    }

    /// <summary>加密响应：AES-256-CBC，初始向量在密文前 16 字节，密钥由 proof secret 与响应 nonce 派生。</summary>
    internal static XmlElement DecryptSoapBody(XmlElement encryptedBody, XmlElement header, byte[] clepSecret)
    {
        string? wantedId = null;
        foreach (XmlElement reference in encryptedBody.GetElementsByTagName("*"))
        {
            if (reference.LocalName != "Reference") continue;
            string? uri = reference.GetAttribute("URI");
            if (!string.IsNullOrEmpty(uri)) { wantedId = uri.TrimStart('#'); break; }
        }

        List<(string Id, byte[] Nonce)> nonces = [];
        foreach (XmlElement token in header.GetElementsByTagName("*"))
        {
            if (token.LocalName != "DerivedKeyToken") continue;
            XmlElement? nonceElement = FirstChildElement(token, "Nonce");
            if (nonceElement is null) continue;
            try
            {
                nonces.Add((token.GetAttribute("Id"), Convert.FromBase64String(nonceElement.InnerText.Trim())));
            }
            catch (FormatException)
            {
                // 坏掉的 nonce 跳过
            }
        }
        byte[]? nonce = nonces.FirstOrDefault(n => n.Id == wantedId).Nonce
                        ?? nonces.FirstOrDefault().Nonce;
        if (nonce is null || nonce.Length == 0)
            throw new InvalidDataException("加密的 Xbox 响应缺少 DerivedKeyToken nonce。");

        byte[] key = DeriveConversationKey(clepSecret, nonce);
        string cipherValue = string.Empty;
        foreach (XmlElement candidate in encryptedBody.GetElementsByTagName("*"))
        {
            if (candidate.LocalName == "CipherValue") { cipherValue = candidate.InnerText.Trim(); break; }
        }
        if (cipherValue.Length == 0) throw new InvalidDataException("加密的 Xbox 响应缺少 CipherValue。");

        byte[] cipherBytes = Convert.FromBase64String(cipherValue);
        if (cipherBytes.Length < 32 || (cipherBytes.Length - 16) % 16 != 0)
            throw new InvalidDataException("Xbox 响应密文长度无效。");

        using Aes aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.IV = cipherBytes.AsSpan(0, 16).ToArray();
        using ICryptoTransform decryptor = aes.CreateDecryptor();
        byte[] plain = decryptor.TransformFinalBlock(cipherBytes, 16, cipherBytes.Length - 16);
        return ParseXml(Encoding.UTF8.GetString(plain));
    }

    /// <summary>SP800-108 CTR-HMAC-SHA256 派生，取前 256 位作为会话密钥。</summary>
    internal static byte[] DeriveConversationKey(byte[] secret, byte[] nonce)
    {
        byte[] material = new byte[4 + HmacKeyLabel.Length + 1 + nonce.Length + 4];
        int offset = 0;
        BinaryPrimitives.WriteUInt32BigEndian(material.AsSpan(offset, 4), 1); offset += 4;
        Encoding.ASCII.GetBytes(HmacKeyLabel).CopyTo(material, offset); offset += HmacKeyLabel.Length;
        material[offset++] = 0;
        nonce.CopyTo(material, offset); offset += nonce.Length;
        BinaryPrimitives.WriteUInt32BigEndian(material.AsSpan(offset, 4), 256);
        return HMACSHA256.HashData(secret, material);
    }

    /// <summary>从设备 proof secret（Base64）里解出 32 字节 HMAC 密钥。</summary>
    internal static byte[] DeriveHmacSecret(string proofSecretBase64)
    {
        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(proofSecretBase64);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("设备 proof token 不是有效 Base64。", exception);
        }
        return Clep.HmacState.Parse(raw)?.Secret()
               ?? throw new InvalidDataException("设备 proof token 的 CLEP 状态格式不受支持。");
    }

    internal static XmlElement ParseXml(string text)
    {
        XmlDocument document = new() { PreserveWhitespace = true };
        try
        {
            document.LoadXml(text);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"Xbox XML 解析失败：{exception.Message}", exception);
        }
        return document.DocumentElement ?? throw new InvalidDataException("Xbox XML 为空。");
    }

    internal static XmlElement? FirstChildElement(XmlElement parent, string localName)
    {
        foreach (XmlNode node in parent.ChildNodes)
            if (node is XmlElement element && element.LocalName == localName) return element;
        return null;
    }

    internal static string XmlEscape(string value)
    {
        StringBuilder builder = new(value.Length);
        foreach (char character in value)
        {
            builder.Append(character switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&apos;",
                _ => character.ToString(),
            });
        }
        return builder.ToString();
    }

    internal static string XmlTime(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>SignedXml 的 Id 解析：模板里的引用用的是 Id / wsu:Id 两种属性。</summary>
    private sealed class SignedXmlWithIds : SignedXml
    {
        internal SignedXmlWithIds(XmlDocument document) : base(document) { }

        public override XmlElement? GetIdElement(XmlDocument? document, string idValue)
        {
            if (document is null) return null;
            foreach (XmlElement element in document.GetElementsByTagName("*"))
            {
                if (element.GetAttribute("Id") == idValue) return element;
                foreach (XmlAttribute attribute in element.Attributes)
                    if (attribute.LocalName == "Id" && attribute.Value == idValue) return element;
            }
            return null;
        }
    }
}
