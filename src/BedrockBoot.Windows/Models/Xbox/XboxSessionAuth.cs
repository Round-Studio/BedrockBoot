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

using BedrockBoot.Core.Models.Xbox;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     多账户启动前的会话准备：申请 Xbox 令牌，并判断所选账户是否根本不需要切换。
///     令牌申请一律经由启动器的任务项进行（见 PlatformCore.CreateXboxSession），不在后台静默跑。
/// </summary>
public static class XboxSessionAuth
{
    /// <summary>
    ///     所选账户是否就是本机已登录的 Xbox 玩家。是的话不接管：官方 XUser 链路自带设备/标题令牌，
    ///     在线状态才正常；桥接管反而会让游戏里显示离线。
    ///     <para>
    ///     按账户配置里缓存的 XUID 对比注册表里的 <c>UserXUID</c>。拿不准（任一侧缺失或格式对不上）
    ///     一律返回 false：多走一遍认证只是慢一点，桥那边还会按 gamertag 再比一次。
    ///     </para>
    /// </summary>
    public static bool IsLocalAccount(string? xuid)
    {
        if (string.IsNullOrWhiteSpace(xuid)) return false;

        string target = xuid.Trim();
        return XboxLoginStatusChecker.GetLocalXboxUsers().Any(user =>
            !string.IsNullOrEmpty(user.XUID) &&
            string.Equals(user.XUID.Trim(), target, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     用 MSA 访问令牌走完整条 Xbox 认证链，返回可直接生成交换会话的预认证结果。
    ///     <paramref name="progress"/> 收到认证链的阶段进度，供任务项显示。
    /// </summary>
    public static async Task<XboxPreauth> AuthenticateAsync(
        string? msaAccessToken,
        IProgress<XboxAuthProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(msaAccessToken))
            throw new InvalidDataException("Microsoft 账户缺少访问令牌，请重新登录该账户。");

        DeviceIdentity identity = DeviceIdentity.Create();
        try
        {
            using XboxAuthClient xbox = new();
            return await xbox.AuthenticateAsync(msaAccessToken, identity, progress, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            identity.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     走完整条认证链并直接生成会话载荷。令牌只在这个方法里存在，返回的只有载荷；
    ///     载荷用完由调用方清零。
    /// </summary>
    public static async Task<byte[]> CreateSessionPayloadAsync(
        string? msaAccessToken,
        IProgress<XboxAuthProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using XboxPreauth preauth = await AuthenticateAsync(msaAccessToken, progress, cancellationToken).ConfigureAwait(false);
        return preauth.TakeSessionPayload();
    }
}
