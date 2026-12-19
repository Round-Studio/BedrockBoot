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
using System.Numerics;
using System.Security.Cryptography;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     Xbox Live 设备许可（CLEP）的算法部分：设备注册时携带的挑战生成、
///     许可证里签名状态块的解析，以及微软 RSA 私钥块（BCRYPT_RSAPRIVATE_BLOB）的解码。
///     <para>
///     逐函数移植自 Better Minecraft Bedrock Launcher 的 device_ticket/clep.rs。
///     常量与运算顺序必须与原实现完全一致：服务端按同一套算法校验。
///     </para>
/// </summary>
internal static class Clep
{
    private const uint MagicLo = 0x4139_3243;
    private const uint MagicHi = 0x2418_1621;
    private const uint MagicHighA = 0x2418;
    private const uint MagicHighB = 0x1621;
    private const uint MagicLowA = 0x4139;
    private const uint MagicLowB = 0x3243;

    /// <summary>许可证里签名状态块的 ID</summary>
    private const uint SignStateBlockId = 0x12d;

    private static readonly Func<uint, uint>[] ForwardRounds =
        [Mix1, Mix2, Mix3, Mix4, Mix5, Mix6, Mix7, Mix8];

    private static readonly Func<uint, uint>[] ReverseRounds =
        [Mix8, Mix7, Mix6, Mix5, Mix4, Mix3, Mix2, Mix1];

    // 原实现用 wrapping_mul / wrapping_sub：乘法与减法都按 32 位回绕，所以全部放在 unchecked 里

    private static uint Mix1(uint value) => unchecked(
        MagicLowB * BitOperations.RotateRight(value ^ MagicHi, 22) - BitOperations.RotateRight(value, 8));

    private static uint Mix2(uint value) => unchecked(
        MagicLowB * (BitOperations.RotateRight(value, 15) ^ MagicHighA));

    private static uint Mix3(uint value) => unchecked(
        (value >> 9) + MagicHighB * BitOperations.RotateLeft(value ^ MagicLowA, 3));

    private static uint Mix4(uint value) => unchecked(
        BitOperations.RotateRight(value, 28) ^ MagicLowA * BitOperations.RotateRight(value ^ MagicHi, 9));

    private static uint Mix5(uint value) => unchecked(
        BitOperations.RotateRight(value, 12) + MagicLowB * BitOperations.RotateRight(value - MagicHi, 14));

    private static uint Mix6(uint value) => unchecked(
        BitOperations.RotateRight(value, 11) ^ MagicHighA * BitOperations.RotateLeft(value ^ MagicHighB, 2));

    private static uint Mix7(uint value) => unchecked(value - MagicLo - MagicHighB);

    private static uint Mix8(uint value) => unchecked(
        MagicLowA * BitOperations.RotateLeft(value ^ MagicHighA, 2) - BitOperations.RotateRight(value, 18));

    private static uint SeedMix(uint value) => unchecked(
        MagicLowB * BitOperations.RotateRight(value - MagicHi, 18) - BitOperations.RotateRight(value, 9));

    private static uint FinishMix(uint value) => unchecked(
        MagicLowA * BitOperations.RotateRight(value + MagicHi, 10) - BitOperations.RotateRight(value, 29));

    private static (uint Low, uint High) ForwardRoundsOf(uint first, uint second)
    {
        uint low = first;
        uint high = second;
        foreach (Func<uint, uint> round in ForwardRounds)
        {
            uint next = low ^ round(high);
            low = high;
            high = next;
        }
        return (low, high);
    }

    private static (uint Low, uint High) ReverseRoundsOf(uint first, uint second)
    {
        uint low = first;
        uint high = second;
        foreach (Func<uint, uint> round in ReverseRounds)
        {
            uint next = high ^ round(low);
            high = low;
            low = next;
        }
        return (low, high);
    }

    private static uint InitialCipherState()
    {
        uint seed = ~unchecked(MagicLowA * BitOperations.RotateRight(MagicHi, 10));
        return ForwardRoundsOf(0, seed).High;
    }

    /// <summary>设备注册挑战的流式混淆器：按 8 字节块链式处理。</summary>
    private sealed class ChallengeCipher
    {
        private uint _low;
        private uint _high;
        private ulong _previousPlain;

        internal ChallengeCipher(uint iv)
        {
            _low = InitialCipherState() ^ iv;
            _high = 0;
            _previousPlain = iv;
        }

        internal uint Low => _low;

        internal ulong TransformBlock(ulong block)
        {
            uint blockLow = (uint)block;
            uint blockHigh = (uint)(block >> 32);
            uint seedLow = _low ^ blockLow;
            uint seedHigh = _high ^ blockHigh ^ SeedMix(seedLow);
            (uint mixedLow, uint mixedHigh) = ReverseRoundsOf(seedLow, seedHigh);
            uint plainLow = (uint)_previousPlain;
            uint plainHigh = (uint)(_previousPlain >> 32);
            uint nextLow = plainLow ^ mixedLow ^ FinishMix(mixedHigh);
            uint nextHigh = mixedHigh ^ plainHigh;
            _low = nextLow;
            _high = nextHigh;
            _previousPlain = block;
            return nextLow | ((ulong)nextHigh << 32);
        }
    }

    private static void ObfuscateChallenge(Span<byte> buffer)
    {
        uint iv = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(4, 4));
        ChallengeCipher cipher = new(iv);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), cipher.Low);
        for (int offset = 8; offset + 8 <= buffer.Length; offset += 8)
        {
            ulong block = BinaryPrimitives.ReadUInt64LittleEndian(buffer.Slice(offset, 8));
            BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(offset, 8), cipher.TransformBlock(block));
        }
    }

    /// <summary>
    ///     生成设备注册时作为组件 8196 / 8197 发送的 CLEP v2 / v4 挑战。
    ///     SMBIOS 与磁盘序列号按原实现的调用方式填全零。
    /// </summary>
    internal static (byte[] V2, byte[] V4) BuildChallenges()
    {
        byte[] v2 = new byte[2048];
        BinaryPrimitives.WriteUInt32LittleEndian(v2.AsSpan(0, 4), 2);
        // 4..260：SMBIOS，260..324：磁盘序列号（全零）；324..328 为 0
        v2[328] = 1;

        byte[] v4 = new byte[2048];
        BinaryPrimitives.WriteUInt32LittleEndian(v4.AsSpan(0, 4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(v4.AsSpan(1231, 4), 1);

        ObfuscateChallenge(v2);
        ObfuscateChallenge(v4);
        return (v2, v4);
    }

    private static uint? ReadUInt32(ReadOnlySpan<byte> bytes, int offset)
    {
        if (offset < 0 || offset + 4 > bytes.Length) return null;
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));
    }

    private static uint[]? ParseSchedule(ReadOnlySpan<byte> bytes, int offset)
    {
        uint[] schedule = new uint[58];
        for (int index = 0; index < schedule.Length; index++)
        {
            uint? value = ReadUInt32(bytes, offset + index * 4);
            if (!value.HasValue) return null;
            schedule[index] = value.Value;
        }
        return schedule;
    }

    // 密钥由许可证调度表里的四个字异或得到，按小端序排成 16 字节
    private static byte[] DecryptKeySchedule(uint[] schedule)
    {
        byte[] key = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(0, 4), schedule[46] ^ schedule[56] ^ 0xE20D_F371 ^ 0xCCB2_2FE6);
        BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(4, 4), schedule[36] ^ schedule[47] ^ 0xDF08_0E39);
        BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(8, 4), schedule[40] ^ schedule[51] ^ 0x6D09_B2F5 ^ 0x2AE1_7AB9);
        BinaryPrimitives.WriteUInt32LittleEndian(key.AsSpan(12, 4), schedule[30] ^ schedule[41] ^ 0x3728_8CEC);
        return key;
    }

    // AES-128-CBC，全零初始向量，不做去填充（密文长度即明文长度）
    private static byte[] DecryptCbcZeroIv(uint[] schedule, ReadOnlySpan<byte> data)
    {
        if (data.Length % 16 != 0) throw new InvalidDataException("CLEP 数据长度不是 16 的倍数。");
        using Aes aes = Aes.Create();
        aes.Key = DecryptKeySchedule(schedule);
        aes.IV = new byte[16];
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        using ICryptoTransform decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(data.ToArray(), 0, data.Length);
    }

    /// <summary>许可证里的签名状态块：解密后得到微软格式的 RSA 私钥块。</summary>
    internal sealed class SigningState
    {
        private readonly byte[] _payload;
        private readonly uint[] _schedule;

        private SigningState(byte[] payload, uint[] schedule)
        {
            _payload = payload;
            _schedule = schedule;
        }

        internal static SigningState? Parse(ReadOnlySpan<byte> bytes)
        {
            uint? version = ReadUInt32(bytes, 0);
            if (version != 4) return null;
            if (bytes.Length < 548) return null;
            byte[] payload = bytes.Slice(4, 544).ToArray();
            uint[]? schedule = ParseSchedule(bytes, 548);
            if (schedule is null) return null;
            return new SigningState(payload, schedule);
        }

        /// <summary>解密出 BCRYPT_RSAPRIVATE_BLOB（RSA2）。</summary>
        internal byte[] RsaKeyBlob() => DecryptCbcZeroIv(_schedule, _payload);
    }

    /// <summary>令牌交换时响应解密用的 HMAC 密钥所在的签名状态块。</summary>
    internal sealed class HmacState
    {
        private readonly byte[] _payload;
        private readonly uint[] _schedule;

        private HmacState(byte[] payload, uint[] schedule)
        {
            _payload = payload;
            _schedule = schedule;
        }

        internal static HmacState? Parse(ReadOnlySpan<byte> bytes)
        {
            uint? version = ReadUInt32(bytes, 0);
            if (version != 4) return null;
            if (bytes.Length < 52) return null;
            byte[] payload = bytes.Slice(4, 48).ToArray();
            uint[]? schedule = ParseSchedule(bytes, 52);
            return schedule is null ? null : new HmacState(payload, schedule);
        }

        /// <summary>解密后取偏移 12..44 的 32 字节作为 HMAC 密钥。</summary>
        internal byte[] Secret()
        {
            byte[] clear = DecryptCbcZeroIv(_schedule, _payload);
            return clear.AsSpan(12, 32).ToArray();
        }
    }

    /// <summary>
    ///     从 Base64 的 SPLicenseBlock 里找出签名状态块。
    ///     块格式：8 字节文件头之后是 (ID u32, 长度 u32, 数据) 的重复。
    /// </summary>
    internal static SigningState SigningStateFromSpLicense(string encoded)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(encoded);
        }
        catch (FormatException)
        {
            throw new InvalidDataException("设备许可证不是有效的 Base64。");
        }
        if (bytes.Length < 8) throw new InvalidDataException("设备许可证数据过短。");

        int offset = 8;
        while (offset + 8 <= bytes.Length)
        {
            uint blockId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4, 4));
            offset += 8;
            if (size > bytes.Length - offset) throw new InvalidDataException("设备许可证块越界。");
            if (blockId == SignStateBlockId)
            {
                return SigningState.Parse(bytes.AsSpan(offset, (int)size))
                       ?? throw new InvalidDataException("设备许可证中的 CLEP 签名状态格式不受支持。");
            }
            offset += (int)size;
        }
        throw new InvalidDataException("设备许可证未包含 CLEP 签名状态。");
    }

    /// <summary>
    ///     把 BCRYPT_RSAPRIVATE_BLOB（RSA2）解码成 RSA 私钥。
    ///     布局：magic "RSA2"、bit length，然后是指数、模数、素数 P、素数 Q 的长度，最后依次是各段大数（小端序长度，大端序数值）。
    /// </summary>
    internal static RSA RsaPrivateFromBlob(byte[] blob)
    {
        if (blob.Length < 24) throw new InvalidDataException("RSA 私钥块过短。");
        if (BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(0, 4)) != BinaryPrimitives.ReadUInt32LittleEndian("RSA2"u8))
            throw new InvalidDataException("RSA 私钥块的标识不是 RSA2。");

        int exponentLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(8, 4));
        int modulusLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(12, 4));
        int primePLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(16, 4));
        int primeQLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(20, 4));
        int cursor = 24;

        ReadOnlySpan<byte> Take(int length)
        {
            if (length < 0 || length > blob.Length - cursor) throw new InvalidDataException("RSA 私钥块数据越界。");
            ReadOnlySpan<byte> slice = blob.AsSpan(cursor, length);
            cursor += length;
            return slice;
        }

        BigInteger exponent = new(Take(exponentLength), isBigEndian: true, isUnsigned: true);
        BigInteger modulus = new(Take(modulusLength), isBigEndian: true, isUnsigned: true);
        BigInteger primeP = new(Take(primePLength), isBigEndian: true, isUnsigned: true);
        BigInteger primeQ = new(Take(primeQLength), isBigEndian: true, isUnsigned: true);

        // BCrypt 私钥块只有 e、n、p、q；.NET 的 RSA 还需要 d、dp、dq、qInv，由 p、q、e 推出
        if (primeP <= 1 || primeQ <= 1 || exponent <= 1)
            throw new InvalidDataException("RSA 私钥块的参数无效。");
        BigInteger phi = (primeP - 1) * (primeQ - 1);
        BigInteger d = ModInverse(exponent, phi);
        return RSA.Create(new RSAParameters
        {
            Modulus = ToUnsignedBigEndian(modulus),
            Exponent = ToUnsignedBigEndian(exponent),
            D = ToUnsignedBigEndian(d),
            P = ToUnsignedBigEndian(primeP),
            Q = ToUnsignedBigEndian(primeQ),
            DP = ToUnsignedBigEndian(d % (primeP - 1)),
            DQ = ToUnsignedBigEndian(d % (primeQ - 1)),
            InverseQ = ToUnsignedBigEndian(ModInverse(primeQ, primeP)),
        });
    }

    private static byte[] ToUnsignedBigEndian(BigInteger value) =>
        value.ToByteArray(isBigEndian: true, isUnsigned: true);

    // 扩展欧几里得求模逆（a 与 m 互素）
    private static BigInteger ModInverse(BigInteger a, BigInteger m)
    {
        BigInteger t = 0, newT = 1;
        BigInteger r = m, newR = a % m;
        while (!newR.IsZero)
        {
            BigInteger quotient = r / newR;
            (t, newT) = (newT, t - quotient * newT);
            (r, newR) = (newR, r - quotient * newR);
        }
        if (r != 1) throw new InvalidDataException("RSA 私钥参数不可逆。");
        return t < 0 ? t + m : t;
    }
}
