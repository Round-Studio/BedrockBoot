using BedrockBoot.Standard.Interface.Page;

namespace BedrockBoot.Views.Pages.FullScreenPage.CapeEditor;

public partial class CapeEditorRoot : IFullScreen
{
    public CapeEditorRoot()
    {
        InitializeComponent();
        NavigationFrame.NavigateTo(new CapeEditorHome());
    }
}