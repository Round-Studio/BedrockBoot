using Avalonia.Controls;
using BedrockBoot.Models.Style;
using BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;

namespace BedrockBoot.Views.Pages.SetupPage;

public partial class SetupAccent : UserControl
{
    public SetupAccent() : this(App.AccentTheme) { }

    internal SetupAccent(AccentThemeService accentTheme)
    {
        InitializeComponent();
        AccentEditor.Content = new PersonalizationColor(accentTheme, showThemeMode: false);
    }
}
