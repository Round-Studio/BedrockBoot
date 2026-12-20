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
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;
using BedrockBoot.Standard.Interface.Platform.Game;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Helper;

internal static class LaunchFailureDialog
{
    public static bool IsUserCancellation(Exception error) =>
        error.GetBaseException() is Win32Exception { NativeErrorCode: 1223 } ||
        error is OperationCanceledException { InnerException: not TimeoutException } canceled &&
        canceled.CancellationToken.IsCancellationRequested;

    public static void Show(LaunchStage stage, Exception error)
    {
        Console.WriteLine($"[Launch/{stage}] {error}");
        var i18n = I18nManager.Instance;
        var title = string.Format(i18n["LaunchWindow.Error.LaunchFailed"], i18n[$"Launch.Stage.{stage}"]);
        var cause = error.GetBaseException();
        var code = GetCode(error);
#if WINDOWS
        if (error is BedrockBoot.Windows.Models.Game.UwpLaunchException { IsPackageAlreadyInstalled: true })
        {
            UwpUninstallDialog.ShowConflict(title, i18n["LaunchWindow.UwpConflict.Content"] + "\n" +
                string.Format(i18n["Launch.Failure.Code"], code));
            return;
        }
#endif
        var messageKey = error is LaunchFailure failure ? failure.MessageKey : cause switch
        {
            TimeoutException or OperationCanceledException => "Launch.Failure.Timeout",
            _ when stage == LaunchStage.Xbox => "Core.Launch.Error.XboxAuth",
            FileNotFoundException or DirectoryNotFoundException => "Launch.Failure.Missing",
            UnauthorizedAccessException => "Launch.Failure.Denied",
            IOException => "Launch.Failure.IO",
            HttpRequestException => "Launch.Failure.Network",
            _ => "Launch.Failure.Generic"
        };
        var message = i18n[messageKey];
        if (messageKey == "Launch.Failure.Generic") message = string.Format(message, cause.GetType().Name);
        DialogHost.Show(new DialogInfo
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message + "\n" + string.Format(i18n["Launch.Failure.Code"], code),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            CloseButtonText = i18n["Shared.Action.Confirm"]
        });
    }

    // Keep service responses, credentials and local paths out of the dialog.
    private static string GetCode(Exception error)
    {
        if (error is LaunchFailure failure) return failure.Code;
        for (Exception? current = error; current != null; current = current.InnerException)
        {
            var http = Regex.Match(current.Message, @"\bHTTP\s+([1-5][0-9]{2})\b", RegexOptions.IgnoreCase);
            var xbox = Regex.Match(current.Message, @"\bXErr(?:Code)?\s*[:=]\s*(0x[0-9a-f]{1,8}|[0-9]{1,10})\b", RegexOptions.IgnoreCase);
            if (xbox.Success) return (http.Success ? http.Value + " · " : "") + xbox.Value;
            if (http.Success) return http.Value;
            if (current is HttpRequestException { StatusCode: { } status }) return $"HTTP {(int)status} {status}";
            if (current is Win32Exception win32) return win32.NativeErrorCode.ToString();
        }
        return $"0x{error.GetBaseException().HResult:X8}";
    }
}
