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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Models.Global;
#if OSX
using BedrockBoot.MacOS.Models.Runtime;
#endif
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.Windows;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Entity;

namespace BedrockBoot.Models.Account.Microsoft;

public static class MsAccountManager
{
    public static ConfigEntity<MsUserConfigRoot>? AccountConfigEntity;

    public static MsUserConfigRoot? Accounts => AccountConfigEntity?.Data;

    public static bool IsLogging { get; private set; } = false;

    /// <summary>保存期间会把内存数据临时换成密文，必须串行</summary>
    private static readonly object SaveLock = new();

    private static CancellationTokenSource? _loginCts;

    public static void CancelLogin()
    {
        try
        {
            _loginCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static Task OnUI(Action action) =>
        Dispatcher.UIThread.InvokeAsync(action).GetTask();

    private static Task<T> OnUI<T>(Func<T> func) =>
        Dispatcher.UIThread.InvokeAsync(func).GetTask();

    static MsAccountManager()
    {
        AccountConfigEntity = new ConfigEntity<MsUserConfigRoot>(PathsList.MsAccountPath);
        AccountConfigEntity.Load();

        // 凭证字段落盘时是密文：先还原成明文供全局使用，旧版本的明文配置顺便迁移一次
        var needsMigration = MsAccountSecret.HasPlaintextCredential(AccountConfigEntity.Data);
        MsAccountSecret.UnprotectInPlace(AccountConfigEntity.Data);
        if (needsMigration) SaveAccounts();

        AccountConfigEntity.AfterSave += (_, _) =>
        {
            if (AccountConfigEntity.Data.SelectUserBUID != null &&
                AccountConfigEntity.Data.Accounts.Count >= 1)
            {
                var buids = AccountConfigEntity.Data.Accounts.Select(x => x.BUID);
                if (!buids.Contains(AccountConfigEntity.Data.SelectUserBUID))
                {
                    AccountConfigEntity.Data.SelectUserBUID = buids.ToArray()[0];
                    SaveAccounts();
                }
            }
#if OSX
            XodusServiceManager.SetActiveProfileByBuid(AccountConfigEntity.Data.SelectUserBUID);
#endif
        };

#if OSX
        XodusServiceManager.SetActiveProfileByBuid(AccountConfigEntity.Data.SelectUserBUID);
#endif
    }

    /// <summary>
    ///     保存账户配置。凭证字段只在写盘那一刻是密文：写入前替换、写完立刻还原，
    ///     因此内存里的 <c>AuthResult</c> 始终是明文，其它业务代码不需要感知加密。
    ///     <para>
    ///     必须串行：两次保存交错时，后一次的"还原"会把前一次尚未写盘的明文重新暴露出来。
    ///     </para>
    /// </summary>
    public static void SaveAccounts()
    {
        lock (SaveLock)
        {
            var data = AccountConfigEntity?.Data;
            if (data is null)
            {
                AccountConfigEntity?.Save();
                return;
            }

            try
            {
                MsAccountSecret.ProtectInPlace(data);
                AccountConfigEntity!.Save();
            }
            finally
            {
                MsAccountSecret.UnprotectInPlace(data);
            }
        }
    }

    public static async Task LoginAccount()
    {
#if OSX
        await LoginWithXodusAsync();
        return;
#else
        if (IsLogging) throw new Exception(I18nManager.Instance["Auth.Login.AlreadyRunning"]);
        IsLogging = true;

        _loginCts?.Dispose();
        var loginCts = new CancellationTokenSource();
        _loginCts = loginCts;

        var dialog = new DialogLoginMsAccountContent();

        await OnUI(() =>
        {
            DialogHost.Show(new()
            {
                Content = dialog,
                Title = I18nManager.Instance["Account.Action.LinkXbox"],
                CloseButtonText = I18nManager.Instance["Shared.Action.Cancel"],
                CloseAction = () =>
                {
                    IsLogging = false;
                    CancelLogin();
                }
            });
        });

        try
        {
            await Task.Run(async () =>
            {
                string? accessToken = null;
                string? refreshToken = null;
                int expiresIn = 3600;
                bool isMsal = false;
                string? msalHomeAccountId = null;

                Console.WriteLine(@"开始设备代码登录流程...");

                var client = new MsaDeviceCodeClient();

                client.OnLoginCallback = (userCode, verificationUri) =>
                {
                    _ = OnUI(() => dialog.SetCopyCode(verificationUri, userCode));
                };

                var progress = new Progress<string>(msg => { _ = OnUI(() => Console.WriteLine(msg)); });

                var (success, tokenData, userCode, verificationUri) =
                    await client.RunDeviceCodeFlowAsync(progress, loginCts.Token)
                        .ConfigureAwait(false);

                if (!success || tokenData == null || string.IsNullOrEmpty(tokenData.AccessToken))
                    throw new Exception(I18nManager.Instance["Auth.Login.FailedOrCancelled"]);

                accessToken = tokenData.AccessToken;
                refreshToken = tokenData.RefreshToken;
                expiresIn = tokenData.ExpiresIn ?? 3600;

                Console.WriteLine(@"开始获取 Xbox 用户凭证");
                var xboxClient = new XboxAuthClient();
                var xboxUserToken = await xboxClient
                    .GetXboxUserTokenAsync(accessToken)
                    .ConfigureAwait(false);

                if (string.IsNullOrEmpty(xboxUserToken))
                    throw new NullReferenceException(I18nManager.Instance["Auth.Login.GetXboxUserCredentialFailed"]);

                Console.WriteLine(@"开始获取 Xbox 用户登录凭证 (XstsToken)");
                var xstsToken = await xboxClient
                    .GetXstsTokenAsync(xboxUserToken)
                    .ConfigureAwait(false);

                if (string.IsNullOrEmpty(xstsToken.xstsToken) ||
                    string.IsNullOrEmpty(xstsToken.xuid) ||
                    string.IsNullOrEmpty(xstsToken.userHash))
                    throw new NullReferenceException(I18nManager.Instance["Auth.Login.GetXstsTokenFailed"]);

                Console.WriteLine(@"开始获取 Xbox 用户档案");
                var peopleClient = new PeopleHubClient();
                string authHeader = $"XBL3.0 x={xstsToken.userHash};{xstsToken.xstsToken}";
                var userProfile = await peopleClient
                    .GetProfileAsync(authHeader, xstsToken.xuid)
                    .ConfigureAwait(false);

                if (userProfile?.ProfileUsers == null || userProfile.ProfileUsers.Length == 0)
                    throw new NullReferenceException(I18nManager.Instance["Auth.Login.GetProfileFailed"]);

                var userInfo = userProfile.ProfileUsers[0];
                var gamertag = userInfo.Settings?.FirstOrDefault(s => s.Id == "Gamertag")?.Value;
                var avatarUrl = userInfo.Settings?.FirstOrDefault(s => s.Id == "GameDisplayPicRaw")?.Value;

                var config = new MsUserConfig
                {
                    AuthResult = new XboxAuthEntry.AuthResult
                    {
                        AccessToken = accessToken,
                        RefreshToken = refreshToken ?? "",
                        ExpiresIn = expiresIn,
                        SavedAt = DateTime.Now,
                    },
                    Xuid = xstsToken.xuid == userInfo.Id ? xstsToken.xuid : null,
                    UserName = gamertag,
                    UserIconUrl = avatarUrl,
                    IsMsal = isMsal,
                    MsalHomeAccountId = msalHomeAccountId
                };

                await OnUI(() =>
                {
                    AccountConfigEntity?.Data.Accounts.Add(config);

                    if (string.IsNullOrEmpty(AccountConfigEntity?.Data.SelectUserBUID))
                        AccountConfigEntity!.Data.SelectUserBUID = config.BUID;

                    SaveAccounts();
                }).ConfigureAwait(false);

                Console.WriteLine($@"登录成功！用户: {gamertag}");
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine(@"登录已取消");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"登录失败: {ex.Message}");
            throw;
        }
        finally
        {
            await OnUI(() =>
            {
                IsLogging = false;
                _ = DialogHost.Close();
            }).ConfigureAwait(false);

            if (ReferenceEquals(_loginCts, loginCts)) _loginCts = null;
            loginCts.Dispose();
        }
#endif
    }

#if OSX
    private static async Task LoginWithXodusAsync()
    {
        if (IsLogging) throw new Exception(I18nManager.Instance["Auth.Login.AlreadyRunning"]);
        IsLogging = true;

        _loginCts?.Dispose();
        var loginCts = new CancellationTokenSource();
        _loginCts = loginCts;

        var statusText = await OnUI(() => new Avalonia.Controls.TextBlock
        {
            Text = "正在准备 Xodus 登录环境...",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            MinWidth = 300
        });

        await OnUI(() =>
        {
            DialogHost.Show(new()
            {
                Content = statusText,
                Title = I18nManager.Instance["Account.Action.LinkXbox"],
                CloseButtonText = I18nManager.Instance["Shared.Action.Cancel"],
                CloseAction = () =>
                {
                    IsLogging = false;
                    CancelLogin();
                }
            });
        });

        XodusAccountProfile? profile = null;
        var createdNew = false;
        var bound = false;

        try
        {
            await Task.Run(async () =>
            {
                if (!XodusServiceManager.IsCliInstalled)
                {
                    await OnUI(() => statusText.Text = "正在下载 xodus-cli 组件...");
                    await XodusServiceManager.EnsureCliInstalledAsync(loginCts.Token).ConfigureAwait(false);
                }

                (profile, createdNew) = XodusServiceManager.GetOrCreateProfileForLogin();

                var signIn = await XodusServiceManager.InteractiveSignInDetailedAsync(
                    msg => _ = OnUI(() => statusText.Text = msg),
                    loginCts.Token,
                    profile.KeychainService).ConfigureAwait(false);

                if (!signIn.Succeeded)
                {
                    throw new Exception(string.IsNullOrWhiteSpace(signIn.Error)
                        ? I18nManager.Instance["Auth.Login.FailedOrCancelled"]
                        : signIn.Error);
                }

                await OnUI(() => statusText.Text = "正在获取 Xbox 用户档案...\n如弹出 macOS 钥匙串授权窗口，请点击「始终允许」。");

                var xsts = await XodusServiceManager
                    .TryGetXboxTokensFromKeychainAsync(profile.KeychainService, loginCts.Token)
                    .ConfigureAwait(false);

                if (xsts == null)
                    throw new NullReferenceException(I18nManager.Instance["Auth.Login.GetXstsTokenFailed"]);

                string? gamertag = xsts.Gamertag;
                string? avatarUrl = null;
                try
                {
                    var peopleClient = new PeopleHubClient();
                    var authHeader = $"XBL3.0 x={xsts.UserHash};{xsts.XstsToken}";
                    var userProfile = await peopleClient
                        .GetProfileAsync(authHeader, xsts.Xuid)
                        .ConfigureAwait(false);

                    var userInfo = userProfile?.ProfileUsers?.FirstOrDefault();
                    if (userInfo != null)
                    {
                        gamertag = userInfo.Settings?.FirstOrDefault(s => s.Id == "Gamertag")?.Value ?? gamertag;
                        avatarUrl = userInfo.Settings?.FirstOrDefault(s => s.Id == "GameDisplayPicRaw")?.Value;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[xodus] 获取 Xbox 头像失败（使用 Gamertag 继续）: {ex.Message}");
                }

                gamertag = string.IsNullOrWhiteSpace(gamertag) ? "Xbox 玩家" : gamertag;

                MsUserConfig? targetConfig = null;
                await OnUI(() =>
                {
                    var accounts = AccountConfigEntity!.Data.Accounts;
                    targetConfig = accounts.FirstOrDefault(a =>
                        !string.IsNullOrEmpty(a.Xuid) && string.Equals(a.Xuid, xsts.Xuid, StringComparison.Ordinal));

                    if (targetConfig == null)
                    {
                        targetConfig = new MsUserConfig
                        {
                            AuthResult = new XboxAuthEntry.AuthResult
                            {
                                AccessToken = string.Empty,
                                RefreshToken = string.Empty,
                                ExpiresIn = 0,
                                SavedAt = DateTime.Now
                            },
                            Xuid = xsts.Xuid,
                            UserName = gamertag,
                            UserIconUrl = avatarUrl,
                            IsMsal = false
                        };
                        accounts.Add(targetConfig);
                    }
                    else
                    {
                        targetConfig.UserName = gamertag;
                        if (!string.IsNullOrWhiteSpace(avatarUrl))
                            targetConfig.UserIconUrl = avatarUrl;
                    }

                    AccountConfigEntity.Data.SelectUserBUID = targetConfig.BUID;
                    SaveAccounts();
                }).ConfigureAwait(false);

                XodusServiceManager.BindProfileToBuid(profile.Id, targetConfig!.BUID, gamertag);
                bound = true;
                Console.WriteLine($"[xodus] 统一登录成功！用户: {gamertag}");
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine(@"登录已取消");
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"登录失败: {ex.Message}");
            throw;
        }
        finally
        {
            if (createdNew && !bound && profile != null)
                XodusServiceManager.DiscardUnusedProfile(profile.Id);

            await OnUI(() =>
            {
                IsLogging = false;
                _ = DialogHost.Close();
            }).ConfigureAwait(false);

            if (ReferenceEquals(_loginCts, loginCts)) _loginCts = null;
            loginCts.Dispose();
        }
    }
#endif

    public static async Task<bool> RefreshAllTokens()
    {
        if (AccountConfigEntity?.Data?.Accounts == null) return false;

        return await Task.Run(async () =>
        {
            var client = new MsaDeviceCodeClient();
            bool anyRefreshed = false;

            foreach (var account in AccountConfigEntity.Data.Accounts)
            {
                if (account.AuthResult == null) continue;

                // MSAL 账户没有 refresh_token，不能因 refresh_token 为空而跳过
                if (!account.IsMsal && string.IsNullOrEmpty(account.AuthResult.RefreshToken)) continue;

                var newToken = await client.RefreshTokenAsync(account)
                    .ConfigureAwait(false);
                if (newToken != null)
                {
                    ApplyToken(account, newToken);
                    anyRefreshed = true;
                }
            }

            if (anyRefreshed)
            {
                await OnUI(SaveAccounts).ConfigureAwait(false);
            }

            return anyRefreshed;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// 刷新指定账户的凭证并写回配置。成功返回刷新后的账户，失败返回 null。
    /// </summary>
    public static async Task<MsUserConfig?> RefreshAccountAsync(MsUserConfig account)
    {
        var client = new MsaDeviceCodeClient();
        var newToken = await client.RefreshTokenAsync(account).ConfigureAwait(false);
        if (newToken == null) return null;

        ApplyToken(account, newToken);
        await OnUI(SaveAccounts).ConfigureAwait(false);
        return account;
    }

    private static void ApplyToken(MsUserConfig account, MsaDeviceCodeClient.TokenData token)
    {
        account.AuthResult ??= new XboxAuthEntry.AuthResult();
        account.AuthResult.AccessToken = token.AccessToken;
        account.AuthResult.RefreshToken = token.RefreshToken;
        account.AuthResult.ExpiresIn = token.ExpiresIn ?? 3600;
        account.AuthResult.SavedAt = DateTime.Now;

        if (token.IsMsal)
        {
            account.IsMsal = true;
            account.MsalHomeAccountId = token.MsalHomeAccountId ?? account.MsalHomeAccountId;
        }
    }

    public static async Task<string?> GetValidAccessToken(string buid)
    {
        var account = AccountConfigEntity?.Data?.Accounts.FirstOrDefault(a => a.BUID == buid);
        if (account?.AuthResult == null) return null;

        if (account.AuthResult.SavedAt.AddSeconds(account.AuthResult.ExpiresIn - 300) < DateTime.Now)
        {
            return await Task.Run(async () =>
            {
                var newToken = await RefreshAccountAsync(account).ConfigureAwait(false);
                return newToken?.AuthResult?.AccessToken;
            }).ConfigureAwait(false);
        }

        return account.AuthResult.AccessToken;
    }
}