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
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DrawContent;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;

namespace BedrockBoot.Views.Pages.SetupPage;

public partial class SetupImport : UserControl
{
    private GameFolderInfo[] _displayedFolders = [];

    public SetupImport()
    {
        InitializeComponent();
    }

    internal static bool HasGameFolders => GlobalModel.Config.Data.GameFolders?.Any(folder =>
        GameInfoHelper.GetExistingGameDirectory(folder.GameFolderPath) != null) == true;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        GlobalModel.Config.AfterSave += OnConfigAfterSave;
        RefreshFolders();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        GlobalModel.Config.AfterSave -= OnConfigAfterSave;
        base.OnUnloaded(e);
    }

    private void OnConfigAfterSave(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsLoaded) RefreshFolders();
        });
    }

    private void RefreshFolders(GameFolderInfo? boundFolder = null)
    {
        var folders = GlobalModel.Config.Data.GameFolders
            .Where(folder => GameInfoHelper.GetExistingGameDirectory(folder.GameFolderPath) != null).ToArray();
        SetupRoot.Instance?.RefreshNextButton();
        NoFoldersText.IsVisible = folders.Length == 0;
        var hasLauncherDirectory = GameInfoHelper.IsGameFolderRegistered(GameInfoHelper.LauncherDirectoryEntry);
        UseLauncherDirectoryCard.IsEnabled = !hasLauncherDirectory;
        UseLauncherDirectoryCard.IsShowActionIcon = !hasLauncherDirectory;
        LauncherDirectoryCheck.IsVisible = hasLauncherDirectory;
        if (_displayedFolders.SequenceEqual(folders)) return;

        _displayedFolders = folders;
        ImportedFolders.Children.Clear();
        foreach (var folder in folders)
        {
            var name = GameFolderHelper.GetDisplayName(folder);
            var path = GameFolderHelper.GetDisplayPath(folder);
            var header = new DockPanel { LastChildFill = false, HorizontalAlignment = HorizontalAlignment.Left };
            var count = new LabelBox
            {
                IsVisible = false,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(count, Dock.Right);
            header.Children.Add(count);

            var nameText = new TextBlock
            {
                Text = name,
                FontSize = 14,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(nameText, name);
            DockPanel.SetDock(nameText, Dock.Left);
            header.Children.Add(nameText);

            var description = new TextBlock { Text = path, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(description, path);

            // Reserve space for the two action buttons and chevron in the shared template.
            header.Margin = description.Margin = new Thickness(0, 0, 96, 0);
            var instances = new StackPanel { Margin = new Thickness(8, 4, 8, 8), Spacing = 4 };
            var expander = new SettingExpander
            {
                MinHeight = 48,
                Glyph = "\uE8B7",
                Header = header,
                Description = description,
                RightContent = new GameFolderItem(folder, showDetails: false),
                Content = instances
            };
            expander.Classes.Add("folder-preview");
            ImportedFolders.Children.Add(expander);
            _ = LoadInstancesAsync(folder, instances, count, folder == boundFolder);
        }
    }

    private static async Task LoadInstancesAsync(GameFolderInfo folder, StackPanel instances, LabelBox count,
        bool showBindingNotice)
    {
        var games = await GameFolderHelper.ScanAsync(folder);
        if (games != null)
        {
            count.Text = games.Count == 0
                ? Localizer.Get("Setup.Import.Preview.NoGamesDetected")
                : Localizer.Get("Setup.Import.Preview.GameCount", games.Count);
            count.IsVisible = true;
            var countDescription = Localizer.Get("GameFolder.Notice.DetectedGames", games.Count);
            ToolTip.SetTip(count, countDescription);
            Avalonia.Automation.AutomationProperties.SetName(count, countDescription);
        }
        if (games is { Count: > 0 })
        {
            foreach (var game in games)
                instances.Children.Add(new MainChooseGameItem(game));
        }
        else
        {
            var key = games == null ? "Setup.Import.Preview.ScanFailed" : "Setup.Import.Preview.NoGames";
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.65 };
            status.Bind(TextBlock.TextProperty, status.GetResourceObservable(key));
            instances.Children.Add(status);
        }

        if (showBindingNotice)
            GameFolderHelper.ShowBound(folder, games?.Count);
    }

    private void UseLauncherDirectory_OnClick(object? sender, RoutedEventArgs e) =>
        AddFolder(GameInfoHelper.LauncherDirectoryEntry, null);

    private void ImportFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogAddGameFolderContent { ShowLauncherDirectoryOption = false };
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Setup.Import.Dialog.AddFolder.Title"],
            Content = dialog,
            CloseButtonText = I18nManager.Instance["Setup.Import.Dialog.AddFolder.Action"],
            SecondaryButtonText = I18nManager.Instance["MainWindow.Common.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () => AddFolder(dialog.FolderPath, dialog.FolderName)
        });
    }

    private void AddFolder(string path, string? name)
    {
        var folder = DialogAddGameFolderContent.CreateFolderInfo(path, name);
        if (folder == null)
        {
            DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["MainWindow.Dialog.Error.Title"],
                Content = I18nManager.Instance["Dialog.AddFolder.Error.InvalidPath"],
                CloseButtonText = I18nManager.Instance["MainWindow.Common.Confirm"]
            });
            return;
        }

        if (GameFolderHelper.TryRegister(folder)) RefreshFolders(folder);
    }

    private void ImportOtherLauncherBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        Models.Global.GlobalModel.MainWindow.OpenDraw(
            new DrawImportOtherLauncherContent(RefreshFolders),
            I18nManager.Instance["Setup.Import.Draw.ImportOther.Title"]
        );
    }
}
