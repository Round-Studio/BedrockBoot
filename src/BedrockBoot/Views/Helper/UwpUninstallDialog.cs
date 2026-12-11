#if WINDOWS
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Standard.Core;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Helper;

internal static class UwpUninstallDialog
{
    private static I18nManager I18n => I18nManager.Instance;

    public static void ShowConflict()
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18n["LaunchWindow.UwpConflict.Title"],
            Content = CreateMessage(I18n["LaunchWindow.Error.UwpUnpackagedVersion"]),
            SecondaryButtonText = I18n["Shared.Action.Cancel"],
            PrimaryButtonText = I18n["LaunchWindow.UwpConflict.TryUninstall"],
            PrimaryAction = ShowUninstall,
            CloseButtonText = I18n["LaunchWindow.UwpConflict.OpenSettings"],
            CloseAction = OpenSettings,
            AccountButton = DialogButtons.CloseButton
        });
    }

    public static void ShowUninstall()
    {
        var message = CreateMessage(I18n["MainPage.Tools.Uninstall.Dialog.Content"]);
        message.Loaded += OnProgressLoaded;
        DialogHost.Show(new DialogInfo
        {
            Title = I18n["MainPage.Tools.Uninstall.Dialog.Title"],
            Content = message
        });

        void OnProgressLoaded(object? sender, RoutedEventArgs args)
        {
            message.Loaded -= OnProgressLoaded;
            Dispatcher.UIThread.Post(async () => await UninstallAsync());
        }
    }

    private static async Task UninstallAsync()
    {
        Exception? failure = null;
        try
        {
            foreach (var type in new[] { MinecraftGameTypeVersion.Release, MinecraftGameTypeVersion.Preview, MinecraftGameTypeVersion.Beta })
            {
                var result = await CoreGlobal.BedrockCore.RemoveUWPGameAsync(type);
                if (result?.ExtendedErrorCode is { HResult: not 0 } error)
                    throw new InvalidOperationException(result.ErrorText, error);
            }
        }
        catch (Exception ex)
        {
            failure = ex;
            Console.WriteLine($"Uninstall failed: {ex}");
        }
        finally
        {
            await DialogHost.Close();
        }

        if (failure != null)
        {
            var detail = failure.GetBaseException().Message;
            ShowError(string.Format(I18n["MainPage.Tools.Uninstall.Error.Content"], detail), offerSettings: true);
        }
    }

    private static void ShowError(string message, bool offerSettings)
    {
        var info = new DialogInfo
        {
            Title = I18n["Shared.Status.Error.Title"],
            Content = CreateMessage(message),
            CloseButtonText = I18n["Shared.Action.Confirm"]
        };

        if (offerSettings)
        {
            info.PrimaryButtonText = info.CloseButtonText;
            info.CloseButtonText = I18n["LaunchWindow.UwpConflict.OpenSettings"];
            info.CloseAction = OpenSettings;
        }

        DialogHost.Show(info);
    }

    private static void OpenSettings()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            ShowError(string.Format(I18n["LaunchWindow.UwpConflict.SettingsError"], ex.Message), offerSettings: false);
        }
    }

    private static TextBlock CreateMessage(string message) => new()
    {
        Text = message,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 460
    };
}
#endif
