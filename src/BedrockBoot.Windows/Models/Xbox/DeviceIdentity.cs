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
using System.Security.Cryptography;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     一次 Xbox 认证用的设备身份：设备 ID 加一把 P-256 签名密钥。
///     密钥用于请求签名（Proof of Possession）；同一把私钥会随会话交给游戏内的 XUser 桥继续签名。
/// </summary>
public sealed class DeviceIdentity : IDisposable
{
    private const uint BCRYPT_ECDSA_PRIVATE_P256_MAGIC = 0x32534345;

    public string Id { get; }
    public ECDsa SigningKey { get; }

    private DeviceIdentity(string id, ECDsa signingKey)
    {
        Id = id;
        SigningKey = signingKey;
    }

    public static DeviceIdentity Create(string? deviceId = null, byte[]? privateBlob = null)
    {
        ECDsa key;
        if (privateBlob is null)
        {
            key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        }
        else
        {
            key = ImportPrivateBlob(privateBlob);
        }

        string id = IsBracedGuid(deviceId)
            ? deviceId!
            : $"{{{Guid.NewGuid()}}}";
        return new DeviceIdentity(id, key);
    }

    private static ECDsa ImportPrivateBlob(byte[] blob)
    {
        if (blob.Length != 104 ||
            BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(0, 4)) != BCRYPT_ECDSA_PRIVATE_P256_MAGIC ||
            BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(4, 4)) != 32)
        {
            throw new InvalidDataException("保存的 Xbox P-256 私钥 blob 无效。");
        }

        byte[] x = blob.AsSpan(8, 32).ToArray();
        byte[] y = blob.AsSpan(40, 32).ToArray();
        byte[] d = blob.AsSpan(72, 32).ToArray();
        ECDsa key = ECDsa.Create();
        try
        {
            key.ImportParameters(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = x, Y = y },
                D = d,
            });
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(x);
            CryptographicOperations.ZeroMemory(y);
            CryptographicOperations.ZeroMemory(d);
        }
    }

    public Dictionary<string, string> CreateProofKey()
    {
        ECParameters parameters = SigningKey.ExportParameters(false);
        if (parameters.Q.X is not { Length: 32 } x || parameters.Q.Y is not { Length: 32 } y)
        {
            throw new CryptographicException("P-256 公钥坐标无效。");
        }

        return new Dictionary<string, string>
        {
            ["alg"] = "ES256",
            ["crv"] = "P-256",
            ["kty"] = "EC",
            ["use"] = "sig",
            ["x"] = Convert.ToBase64String(x),
            ["y"] = Convert.ToBase64String(y),
        };
    }

    /// <summary>BCRYPT ECDSA P-256 私钥 blob（ECCPRIVATEBLOB），游戏内桥用它在进程里继续签名。</summary>
    public byte[] ExportBcryptPrivateBlob()
    {
        ECParameters parameters = SigningKey.ExportParameters(true);
        if (parameters.Q.X is not { Length: 32 } x ||
            parameters.Q.Y is not { Length: 32 } y ||
            parameters.D is not { Length: 32 } d)
        {
            throw new CryptographicException("P-256 私钥参数不完整。");
        }

        byte[] blob = new byte[104];
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(0, 4), BCRYPT_ECDSA_PRIVATE_P256_MAGIC);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(4, 4), 32);
        x.CopyTo(blob, 8);
        y.CopyTo(blob, 40);
        d.CopyTo(blob, 72);
        return blob;
    }

    public byte[] SignP1363(ReadOnlySpan<byte> data)
    {
        return SigningKey.SignData(
            data,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    private static bool IsBracedGuid(string? value) =>
        value is not null &&
        value.Length >= 2 &&
        value[0] == '{' &&
        value[^1] == '}' &&
        Guid.TryParse(value[1..^1], out _);

    public void Dispose() => SigningKey.Dispose();
}
