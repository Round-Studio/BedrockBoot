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

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     Xbox 设备票据的缓存与获取：设备许可证和旧式设备令牌用 DPAPI 加密落盘，
///     每次需要时换取紧凑 RPS 票据（缓存新鲜则直接换，过期则刷新设备令牌，失败则重新注册设备）。
///     <para>编排逻辑与 Better Minecraft Bedrock Launcher 的 device_ticket 模块一致。</para>
/// </summary>
internal static class XboxDeviceTicketStore
{
    private const string Prefix = "dpapi:v1:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BedrockBoot.XboxDeviceTicket.v1");
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static string FilePath => Path.Combine(PathsList.ConfigFolderPath, "account", "XboxDeviceTicket.dat");

    private sealed class State
    {
        [JsonPropertyName("device")] public XboxDeviceTicketClient.StoredDevice? Device { get; set; }
        [JsonPropertyName("token")] public XboxDeviceTicketClient.LegacyDeviceToken? Token { get; set; }
        [JsonPropertyName("tokenOwner")] public string? TokenOwner { get; set; }
    }

    /// <summary>
    ///     取当前可用的 RPS 设备票据。并发调用会串行化（避免重复注册设备）。
    /// </summary>
    internal static async Task<string> GetRpsTicketAsync(HttpClient client, CancellationToken cancellationToken)
    {
        XboxDeviceTicketClient ticketClient = new(client);
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            State state = Load();
            XboxDeviceTicketClient.LegacyDeviceToken token;
            if (state.Device is not null && state.Token is not null &&
                state.TokenOwner == state.Device.Username && IsFresh(state.Token.Expires))
            {
                token = state.Token;
            }
            else if (state.Device is not null)
            {
                try
                {
                    token = await ticketClient.AuthenticateDeviceAsync(state.Device, cancellationToken).ConfigureAwait(false);
                    SaveToken(state, token);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested && !IsTransient(exception))
                {
                    Console.WriteLine($@"Xbox 设备凭证刷新失败，将重新注册设备：{exception.Message}");
                    (state, token) = await RegisterNewAsync(ticketClient, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                (state, token) = await RegisterNewAsync(ticketClient, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return await ticketClient.ExchangeDeviceTicketAsync(token, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && !IsTransient(exception))
            {
                Console.WriteLine($@"Xbox 设备令牌交换失败，将刷新设备凭证后重试：{exception.Message}");
                try
                {
                    token = await ticketClient.AuthenticateDeviceAsync(state.Device!, cancellationToken).ConfigureAwait(false);
                    SaveToken(state, token);
                    return await ticketClient.ExchangeDeviceTicketAsync(token, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception retryException) when (!cancellationToken.IsCancellationRequested && !IsTransient(retryException))
                {
                    Console.WriteLine($@"Xbox 设备凭证刷新失败，将重新注册设备：{retryException.Message}");
                    (state, token) = await RegisterNewAsync(ticketClient, cancellationToken).ConfigureAwait(false);
                    return await ticketClient.ExchangeDeviceTicketAsync(token, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<(State, XboxDeviceTicketClient.LegacyDeviceToken)> RegisterNewAsync(
        XboxDeviceTicketClient ticketClient, CancellationToken cancellationToken)
    {
        XboxDeviceTicketClient.StoredDevice device = await ticketClient.RegisterDeviceAsync(cancellationToken).ConfigureAwait(false);
        XboxDeviceTicketClient.LegacyDeviceToken token =
            await ticketClient.AuthenticateDeviceAsync(device, cancellationToken).ConfigureAwait(false);
        State state = new() { Device = device };
        SaveToken(state, token);
        return (state, token);
    }

    private static void SaveToken(State state, XboxDeviceTicketClient.LegacyDeviceToken token)
    {
        state.Token = token;
        state.TokenOwner = state.Device!.Username;
        Save(state);
    }

    // 令牌过期时间留 5 分钟余量，过期或解析不了都当作需要刷新
    private static bool IsFresh(string expires) =>
        DateTimeOffset.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
        expiry > DateTimeOffset.UtcNow.AddMinutes(5);

    // 网络故障与服务端临时错误才值得原样抛出；协议/格式错误才触发刷新或重新注册
    private static bool IsTransient(Exception exception) => exception switch
    {
        HttpRequestException http => http.StatusCode is null ||
                                     (int)http.StatusCode is 408 or 429 or >= 500,
        TaskCanceledException => true,
        TimeoutException => true,
        _ => false,
    };

    private static State Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new State();
            string text = File.ReadAllText(FilePath, Encoding.UTF8).Trim();
            if (text.Length == 0) return new State();
            if (text.StartsWith(Prefix, StringComparison.Ordinal))
            {
                byte[] cipher = Convert.FromBase64String(text[Prefix.Length..]);
                byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                text = Encoding.UTF8.GetString(plain);
            }
            return JsonSerializer.Deserialize<State>(text) ?? new State();
        }
        catch (Exception exception)
        {
            Console.WriteLine($@"读取 Xbox 设备票据缓存失败，忽略：{exception.Message}");
            return new State();
        }
    }

    private static void Save(State state)
    {
        try
        {
            string directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            string json = JsonSerializer.Serialize(state);
            try
            {
                byte[] cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser);
                File.WriteAllText(FilePath, Prefix + Convert.ToBase64String(cipher), Encoding.UTF8);
            }
            catch (CryptographicException)
            {
                // DPAPI 不可用时退回明文（与账户凭证的处理一致）
                File.WriteAllText(FilePath, json, Encoding.UTF8);
            }
        }
        catch (Exception exception)
        {
            Console.WriteLine($@"保存 Xbox 设备票据缓存失败：{exception.Message}");
        }
    }
}
