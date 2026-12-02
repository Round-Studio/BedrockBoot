using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using BedrockBoot.Standard.Interface.ModLoader;

namespace BedrockBoot.Views.Control.Items;

public partial class ModLoaderInstallItem : UserControl
{
    private readonly IModsLoader _loaderInstance;

    public ModLoaderInstallItem()
    {
        InitializeComponent();
    }

    public ModLoaderInstallItem(IModsLoader loaderInstance) : this()
    {
        _loaderInstance = loaderInstance;
        LoaderDesc.Text = loaderInstance.InstallDescription;
        LoaderName.Text = loaderInstance.InstallName;
        ImageRenderWidget.Update(loaderInstance.InstallIconUri);
    }
}