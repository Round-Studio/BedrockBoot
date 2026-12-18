using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum;

namespace BedrockBoot.Views.Control.Items;

public partial class InstanceFolderButton : Button
{
    public Func<VersionConfig?>? ResolveInstance { get; set; }
    protected override Type StyleKeyOverride => typeof(Button);

    public InstanceFolderButton() => InitializeComponent();

    private void Open(Func<VersionConfig, string> folder)
    {
        if (ResolveInstance?.Invoke() is { } config)
            PlatformCore.OpenFolder!.Open(folder(config));
    }

    private void MenuOpenFolder_OnClick(object? sender, RoutedEventArgs e) => Open(config => config.VersionPath!);
    private void MenuOpenConfigFolder_OnClick(object? sender, RoutedEventArgs e) => Open(config => Path.Combine(config.VersionPath!, "config"));

    private void MenuOpenSkinFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.SkinPackFolder));

    private void MenuOpenBehaviorFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.BehaviorPackFolder));

    private void MenuOpenResourceFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.ResourcePackFolder));

    private void MenuOpenSkinDevFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.DevelopSkinPackFolder));

    private void MenuOpenBehaviorDevFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.DevelopBehaviorPackFolder));

    private void MenuOpenResourceDevFolder_OnClick(object? sender, RoutedEventArgs e) =>
        Open(config => IsolationCore.GetInstanceFolderPath(config, InstanceFolderType.DevelopResourcePackFolder));
}
