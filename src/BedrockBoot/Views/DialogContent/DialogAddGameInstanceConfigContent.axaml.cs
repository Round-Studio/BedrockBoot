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
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using BedrockBoot.Core.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Integration;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogAddGameInstanceConfigContent : UserControl
{
    private readonly IntegrationPreview? _preview;
    internal string? Folder => (GameFolder.SelectedItem as ComboBoxItem)?.Tag as string;
    internal bool CanInstall { get; private set; }
    internal event Action? OptionsChanged;
    internal event Action? FolderChanged;

    public DialogAddGameInstanceConfigContent() => InitializeComponent();

    internal DialogAddGameInstanceConfigContent(IntegrationPreview preview) : this()
    {
        _preview = preview;
        var info = preview.Info;
        PackTitle.Text = $"{info.Name} · {string.Join('.', info.Version)}";
        PackAuthors.Text = string.Join(", ", info.Authors.Select(a => a.Name));
        PackAuthors.IsVisible = info.Authors.Count > 0;
        GameBuild.Text = $"Minecraft {info.VersionInfo.VersionStr} · {info.VersionInfo.BuildType}";
        Description.Text = info.Description;
        Description.IsVisible = !string.IsNullOrWhiteSpace(info.Description);
        if (preview.Icon != null)
        {
            using var stream = new MemoryStream(preview.Icon);
            PackIcon.Source = Bitmap.DecodeToWidth(stream, 120);
            PackIcon.IsVisible = true;
        }
        Readme.Text = preview.Readme;
        Readme.IsVisible = !string.IsNullOrWhiteSpace(preview.Readme);
        TermsPanel.IsVisible = !string.IsNullOrWhiteSpace(preview.Licence);
        Licence.Text = preview.Licence;
        AcceptLicence.IsVisible = info.MostAllowLicence;
        TrustMods.IsVisible = preview.HasMods;
        GameName.Text = info.Name;
        var data = GlobalModel.Config.Data;
        foreach (var folder in data.GameFolders)
            GameFolder.Items.Add(new ComboBoxItem { Content = GameFolderHelper.GetDisplayLabel(folder), Tag = folder.GameFolderPath });
        if (GameFolder.Items.Count > 0) GameFolder.SelectedIndex = Math.Clamp(data.GameFolderSelIndex, 0, GameFolder.Items.Count - 1);
        var gdk = info.VersionInfo.BuildType == "GDK";
        DataHint.Text = I18nManager.Instance[gdk && !OperatingSystem.IsLinux() ? "Integration.Isolated" : "Integration.SharedData"];
        PlayerPanel.IsVisible = gdk && preview.HasWorlds;
        if (PlayerPanel.IsVisible)
        {
            foreach (var profile in GdkUserFolderHelper.GetKnownProfiles().DistinctBy(x => x.Xuid))
                if (ulong.TryParse(profile.Xuid, out var id) && id != 0)
                    Player.Items.Add(new ComboBoxItem { Content = $"{profile.Gamertag} · {id}", Tag = profile.Xuid });
            Player.IsVisible = Player.Items.Count > 0;
            Player.SelectionChanged += (_, _) => Xuid.Text = (Player.SelectedItem as ComboBoxItem)?.Tag as string;
            if (Player.IsVisible) Player.SelectedIndex = 0;
        }
        GameFolder.SelectionChanged += (_, _) =>
        {
            FolderChanged?.Invoke();
            Validate();
        };
        GameName.TextChanged += (_, _) => Validate();
        Xuid.TextChanged += (_, _) => Validate();
        AcceptLicence.IsCheckedChanged += (_, _) => Validate();
        TrustMods.IsCheckedChanged += (_, _) => Validate();
        Validate();
    }

    internal void Restore(IntegrationInstall request)
    {
        GameName.Text = request.Name;
        GameFolder.SelectedItem = GameFolder.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == request.Folder);
        AcceptLicence.IsChecked = request.AcceptLicence;
        TrustMods.IsChecked = request.TrustMods;
        if (request.User != null)
        {
            Player.SelectedItem = Player.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == request.PlayerXuid);
            Xuid.Text = request.PlayerXuid;
        }
        Validate();
    }

    private string? User => ulong.TryParse(Xuid.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var xuid) && xuid != 0
        ? GdkUserFolderHelper.GetFolderId(xuid) : null;

    private bool Validate()
    {
        var error = Folder == null || !IntegrationInstaller.Available(Folder, GameName.Text?.Trim() ?? "") ? "Integration.Conflict" :
            PlayerPanel.IsVisible && User == null ? "Integration.NoPlayer" : null;
        ErrorText.IsVisible = error != null;
        ErrorText.Text = error == null ? "" : I18nManager.Instance[error];
        CanInstall = error == null && (!_preview!.Info.MostAllowLicence || AcceptLicence.IsChecked == true) &&
                     (!_preview.HasMods || TrustMods.IsChecked == true);
        OptionsChanged?.Invoke();
        return CanInstall;
    }

    internal IntegrationInstall? CreateRequest(string file) => !Validate() ? null :
        new(file, _preview!, Folder!, GameName.Text!.Trim(), AcceptLicence.IsChecked == true, TrustMods.IsChecked == true, User, Xuid.Text?.Trim());
}
