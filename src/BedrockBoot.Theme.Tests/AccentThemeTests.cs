using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.VisualTree;
using AvaMotion.Controls.Text;
using BedrockBoot.Models.Style;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.Control.Widgets;
using BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;
using BedrockBoot.Views.Pages.SetupPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Style.Core;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Navigation.LeftSelectBar;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.View;
using Round.SDK.Entity;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(BedrockBoot.Theme.Tests.ThemeTestApplication))]

namespace BedrockBoot.Theme.Tests;

public sealed class ThemeTestApplication : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<ThemeTestApplication>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    public override void Initialize()
    {
        Resources["Shared.Action.Confirm"] = "OK";
        ThemeManager.Initialize(this);
        Styles.Add(new OnePointTheme());
        var assembly = new Uri("avares://BedrockBoot/");
        Styles.Add(new StyleInclude(assembly) { Source = new Uri(assembly, "Style/Controls/AccentStates.axaml") });
        Styles.Add(new StyleInclude(assembly) { Source = new Uri(assembly, "Style/Controls/LabelBox.axaml") });
    }
}

public class AccentThemeTests
{
    [AvaloniaFact]
    public void SettingsPagePreviewsCancelsAndPersistsAccent()
    {
        var path = Path.GetTempFileName();
        try
        {
            var config = new ConfigEntity<ConfigEntry>(path);
            var theme = new AccentThemeService(Application.Current!, config);
            theme.Apply();
            var page = new PersonalizationColor(theme);
            var window = new Window { Content = page, Width = 850, Height = 900 };
            window.Show();
            try
            {
                var adaptive = page.FindControl<ToggleSwitch>("AdaptiveColors")!;
                Assert.False(config.Data.StyleConfig.UseAdaptiveAccentColors);
                Assert.False(adaptive.IsChecked);
                Assert.False(theme.UsesAdaptiveColors);
                Assert.Equal(theme.BaseColor, BrushColor(Assert.IsAssignableFrom<IBrush>(Application.Current!.Resources["AccentBackgroundBrush"])));
                var themeCard = Assert.IsType<SettingCard>(page.FindControl<Control>("ThemeCard"));
                var themeSelector = Assert.IsType<ListBox>(themeCard.Content);
                Assert.Contains("Segmented", themeSelector.Classes);
                Assert.Equal(3, themeSelector.Items.Count);
                var customColorCard = Assert.IsType<SettingCard>(page.FindControl<Control>("CustomColorCard"));
                Assert.Same(page.FindControl<Button>("CustomButton"), customColorCard.Content);
                var accentExpander = Assert.IsType<SettingExpander>(page.FindControl<Control>("AccentExpander"));
                var presets = page.FindControl<ItemView>("ColorsView")!;
                var original = theme.BaseColor;
                presets.SelectedIndex = 16;
                Assert.Null(Assert.IsType<Border>(Assert.IsType<ItemViewItem>(presets.SelectedItem).Content).Child);
                var blue = Color.Parse("#0078D4");
                Assert.Equal(blue, theme.CurrentColor);
                Assert.NotEqual(original, theme.CurrentColor);

                var lightSample = page.FindControl<AccentThemePreview>("LightPreview")!;
                var darkSample = page.FindControl<AccentThemePreview>("DarkPreview")!;
                var lightButton = lightSample.GetVisualDescendants().OfType<Button>().First();
                var darkButton = darkSample.GetVisualDescendants().OfType<Button>().First();
                var lightRoles = AccentPalette.Create(blue).Map(false);
                var disabled = lightSample.GetVisualDescendants().OfType<Button>().Single(button => !button.IsEnabled);
                Part(disabled, "Path_Border").Transitions = null;
                adaptive.IsChecked = true;
                Assert.Equal(lightRoles.Fill, BrushColor(lightButton.Background));
                Assert.Equal(Colors.White, BrushColor(lightButton.Foreground));
                Assert.Equal(Colors.White, BrushColor(Assert.Single(lightButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                Assert.Equal(Colors.Black, BrushColor(Assert.Single(darkButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                Assert.Equal(Colors.Black, BrushColor(darkButton.Foreground));
                Assert.NotEqual(BrushColor(lightButton.Background), BrushColor(darkButton.Background));
                Assert.Equal(lightRoles.DisabledForeground, BrushColor(disabled.Foreground));
                Assert.Equal(lightRoles.Disabled, BrushColor(Part(disabled, "Path_Border").Background));

                Assert.True(adaptive.IsChecked);
                adaptive.IsChecked = false;
                Assert.False(new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.UseAdaptiveAccentColors);
                Assert.Equal(blue, BrushColor(Assert.IsAssignableFrom<IBrush>(Application.Current!.Resources["AccentBackgroundBrush"])));
                Assert.Equal(blue, BrushColor(lightButton.Background));
                Assert.Equal(blue, BrushColor(darkButton.Background));
                Assert.Equal(Colors.White, BrushColor(Assert.Single(darkButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                theme.Preview(Colors.Red);
                Assert.Equal(Colors.Red, BrushColor(Assert.IsAssignableFrom<IBrush>(Application.Current.Resources["AccentBackgroundBrush"])));
                theme.Preview(null);
                Assert.Equal(blue, theme.BaseColor);

                adaptive.IsChecked = true;
                Assert.True(new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.UseAdaptiveAccentColors);
                Assert.Equal(blue, theme.CurrentColor);
                Assert.Equal(lightRoles.Fill, BrushColor(Assert.IsAssignableFrom<IBrush>(lightSample.Resources["AccentBackgroundBrush"])));
                Assert.Equal(Colors.Black, BrushColor(Assert.Single(darkButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                Assert.Equal(lightRoles.Fill, BrushColor(lightButton.Background));

                Part(lightButton, "Path_Border").Transitions = null;
                Part(lightButton, "Path_Background").Transitions = null;
                var pointer = lightButton.TranslatePoint(new Point(lightButton.Bounds.Width / 2,
                    lightButton.Bounds.Height / 2), window)!.Value;
                window.MouseMove(pointer);
                Assert.True(lightButton.IsPointerOver);
                Assert.Equal(1, Part(lightButton, "Path_Background").Opacity);
                Assert.Equal(lightRoles.Hover, BrushColor(Part(lightButton, "Path_Background").Background));
                window.MouseDown(pointer, MouseButton.Left);
                Assert.True(lightButton.IsPressed);
                Assert.Equal(lightRoles.Pressed, BrushColor(Part(lightButton, "Path_Border").Background));
                window.MouseUp(pointer, MouseButton.Left);

                var picker = page.FindControl<ColorView>("Picker")!;
                Click(page.FindControl<Button>("CustomButton")!);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Contains(picker.GetVisualDescendants(), visual => visual is ColorSpectrum);
                var pickerOrigin = picker.TranslatePoint(default, page)!.Value;
                var lightOrigin = lightSample.TranslatePoint(default, page)!.Value;
                var darkOrigin = darkSample.TranslatePoint(default, page)!.Value;
                Assert.True(lightOrigin.X >= pickerOrigin.X + picker.Bounds.Width);
                Assert.Equal(lightOrigin.X, darkOrigin.X);
                Assert.True(darkOrigin.Y > lightOrigin.Y);
                var hex = page.FindControl<TextBox>("HexInput")!;
                var confirm = page.FindControl<Button>("ConfirmColor")!;
                var cancel = page.FindControl<Button>("CancelColor")!;
                Assert.Equal(cancel.Bounds.Size, confirm.Bounds.Size);
                Assert.True(confirm.Bounds.Width >= 88 && confirm.Bounds.Height >= 34);
                Assert.True(hex.IsEffectivelyVisible);
                Assert.False(presets.IsEffectivelyVisible);
                var modelSelector = page.FindControl<ListBox>("ColorModelSelector")!;
                Assert.False(modelSelector.IsEffectivelyVisible);
                picker.SelectedIndex = (int)ColorViewTab.Components;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(modelSelector.IsEffectivelyVisible);
                var redInput = picker.GetVisualDescendants().OfType<NumericUpDown>()
                    .Single(input => input.Name == "Component1NumericUpDown");
                var spinner = redInput.GetVisualDescendants().OfType<ButtonSpinner>().Single();
                var numericText = redInput.GetVisualDescendants().OfType<TextBox>().Single();
                Assert.False(spinner.IsVisible);
                Assert.True(numericText.Bounds.Width >= 40);
                redInput.Value = 12;
                Assert.Equal(12, picker.Color.R);
                modelSelector.SelectedIndex = 1;
                Assert.Equal(ColorModel.Hsva, picker.ColorModel);
                modelSelector.SelectedIndex = 0;
                Assert.Equal(ColorModel.Rgba, picker.ColorModel);

                hex.Text = "#D2118A";
                Assert.Equal(Color.Parse("#D2118A"), picker.Color);
                Assert.Equal(picker.Color, theme.CurrentColor);
                Assert.Equal("#0078D4", new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.BaseAccentColor);
                hex.Text = "#D21";
                Assert.False(confirm.IsEnabled);
                hex.Text = "#D21XXX";
                Assert.False(confirm.IsEnabled);
                Click(confirm);
                Assert.Equal("#0078D4", config.Data.StyleConfig.BaseAccentColor);
                Click(page.FindControl<Button>("CancelColor")!);
                Assert.Equal(blue, theme.CurrentColor);
                Assert.True(presets.IsEffectivelyVisible);

                Click(page.FindControl<Button>("CustomButton")!);
                picker.Color = Color.Parse("#1AF2C8");
                Assert.Equal("#1AF2C8", hex.Text);
                accentExpander.IsExpanded = false;
                Assert.Equal(blue, theme.CurrentColor);
                Assert.Equal("#0078D4", config.Data.StyleConfig.BaseAccentColor);
                accentExpander.IsExpanded = true;

                Click(page.FindControl<Button>("CustomButton")!);
                picker.Color = Color.Parse("#1AF2C8");
                Click(confirm);
                var fillBefore = BrushColor(lightButton.Background);
                Assert.Equal("#1AF2C8", config.Data.StyleConfig.BaseAccentColor);

                var resources = Application.Current!.Resources;
                var appFill = Assert.IsAssignableFrom<ISolidColorBrush>(resources["AccentBackgroundBrush"]);
                theme.SetMode(ThemeModelEnum.Light);
                Assert.Same(appFill, resources["AccentBackgroundBrush"]);
                Assert.Equal(fillBefore, appFill.Color);
                Assert.Equal(Color.Parse("#1AF2C8"), theme.BaseColor);
                Assert.Equal(fillBefore, BrushColor(lightButton.Background));
                var reloaded = new ConfigEntity<ConfigEntry>(path).Data.StyleConfig;
                Assert.Equal("#1AF2C8", reloaded.BaseAccentColor);
                Assert.Equal(ThemeModelEnum.Light, reloaded.LightThemeType);

                theme.SetMode(ThemeModelEnum.System);
                theme.SetSystemAccent(true);
                theme.Preview(Colors.Red);
                theme.Preview(null);
                reloaded = new ConfigEntity<ConfigEntry>(path).Data.StyleConfig;
                Assert.Equal(ThemeModelEnum.System, reloaded.LightThemeType);
                Assert.True(reloaded.UseSystemAccentColor);
                Assert.Equal("#1AF2C8", reloaded.BaseAccentColor);

                CheckCompositeButtonContent(window, theme);
                CheckDialogsAndLabels(window, theme);
                CheckNavigationAndVersionLabels(window, theme);
                CheckSetupAccent(window, theme, path);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void CheckCompositeButtonContent(Window window, AccentThemeService theme)
    {
        var label = new TextBlock { Text = "Launch" };
        var icon = new FontIcon { Glyph = "\uE768" };
        var animated = new AnimationTextBlock { Text = "Instance" };
        window.Content = new Button
        {
            Classes = { "NoBorder", "AccentFill" },
            Content = new StackPanel { Children = { label, icon, animated } }
        };
        window.UpdateLayout();

        Check(ThemeModelEnum.Dark, Colors.Black);
        Check(ThemeModelEnum.Light, Colors.White);

        void Check(ThemeModelEnum mode, Color expected)
        {
            theme.SetMode(mode);
            Assert.Equal(expected, BrushColor(label.Foreground));
            Assert.Equal(expected, BrushColor(icon.Foreground));
            var characters = animated.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.NotEmpty(characters);
            Assert.All(characters, character => Assert.Equal(expected, BrushColor(character.Foreground)));
        }
    }

    private static void CheckDialogsAndLabels(Window window, AccentThemeService theme)
    {
        var dialogs = Enum.GetValues<DialogButtons>().Select(button => new DialogContent(new DialogInfo
        {
            AccountButton = button,
            PrimaryButtonText = "Apply",
            SecondaryButtonText = "Details",
            CloseButtonText = "Close"
        })).ToArray();

        var labels = new[]
        {
            new LabelBox { Text = "Default" },
            new LabelBox { Background = Brushes.DarkRed, Text = "Critical" },
            new LabelBox { Background = Brushes.Orange, Text = "Warning" },
            new LabelBox { Background = new SolidColorBrush(Color.FromArgb(0x66, 0x80, 0x80, 0x80)), Text = "Pending" }
        };
        var toggleText = new TextBlock { Text = "Selected" };
        var toggle = new ToggleButton { IsChecked = true, Content = toggleText };

        var panel = new StackPanel();
        panel.Children.AddRange(dialogs);
        panel.Children.AddRange(labels);
        panel.Children.Add(toggle);
        window.Content = panel;
        window.UpdateLayout();

        Check(ThemeModelEnum.Dark, Colors.Black, Colors.White);
        Check(ThemeModelEnum.Light, Colors.White, Colors.Black);

        theme.SetAdaptiveColors(false);
        window.UpdateLayout();
        var dialogAction = dialogs[0].GetVisualDescendants().OfType<Button>()
            .Single(button => button.Classes.Contains("AccentBorder"));
        Assert.Equal(Colors.Black, BrushColor(Assert.Single(dialogAction.GetVisualDescendants().OfType<TextBlock>()).Foreground));
        Assert.Equal(Colors.Black, BrushColor(Assert.Single(labels[0].GetVisualDescendants().OfType<TextBlock>()).Foreground));
        Assert.Same(Brushes.DarkRed, Assert.Single(labels[1].GetVisualDescendants().OfType<Border>()).Background);
        theme.SetAdaptiveColors(true);

        void Check(ThemeModelEnum mode, Color accentForeground, Color neutralForeground)
        {
            theme.SetMode(mode);
            window.UpdateLayout();
            foreach (var dialog in dialogs)
            {
                foreach (var button in dialog.GetVisualDescendants().OfType<Button>())
                {
                    var expected = button.Classes.Contains("AccentBorder") ? accentForeground : neutralForeground;
                    Assert.Equal(expected, BrushColor(button.Foreground));
                    Assert.Equal(expected, BrushColor(Assert.Single(button.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                }
            }

            Assert.Equal(accentForeground, BrushColor(toggleText.Foreground));
            foreach (var label in labels)
            {
                var text = Assert.Single(label.GetVisualDescendants().OfType<TextBlock>());
                var border = Assert.Single(label.GetVisualDescendants().OfType<Border>());
                Assert.Equal(accentForeground, BrushColor(text.Foreground));
                Assert.True(AccentPalette.Contrast(BrushColor(border.Background), accentForeground) >= 4.5);
            }
        }
    }

    private static void CheckNavigationAndVersionLabels(Window window, AccentThemeService theme)
    {
        var firstTab = new LeftSelectBarItem { ItemText = "Details" };
        var secondTab = new LeftSelectBarItem { ItemText = "Settings" };
        var tabs = new LeftSelectBar { Items = { firstTab, secondTab }, SelectedIndex = 0 };
        var search = new SearchItem(new SearchResultItemInfo
        {
            Name = "Minecraft",
            VersionLabels = { "Beta", "UWP" },
            HeaderLabels = { "Loader" }
        });
        var recommendation = new SmallGameView { Labels = ["Release", "GDK"] };
        var instanceLabel = new LabelBox { Text = "Preview", Classes = { "VersionMetadata" } };
        window.Content = new StackPanel { Children = { tabs, search, recommendation, instanceLabel } };
        window.UpdateLayout();

        var searchLabels = search.FindControl<StackPanel>("HeaderLabelsPanel")!.Children.OfType<LabelBox>().ToArray();
        Assert.Equal(new[] { "Beta", "UWP", "Loader" }, searchLabels.Select(label => label.Text));
        var recommendationLabels = recommendation.GetVisualDescendants().OfType<LabelBox>().ToArray();
        Assert.Equal(2, recommendationLabels.Length);

        Check(ThemeModelEnum.Dark, Colors.Black, Colors.White);
        tabs.SelectedIndex = 1;
        Check(ThemeModelEnum.Light, Colors.White, Colors.Black);

        void Check(ThemeModelEnum mode, Color accentForeground, Color neutralForeground)
        {
            theme.SetMode(mode);
            window.UpdateLayout();
            CheckTab(firstTab, tabs.SelectedIndex == 0 ? accentForeground : neutralForeground);
            CheckTab(secondTab, tabs.SelectedIndex == 1 ? accentForeground : neutralForeground);
            var palette = AccentPalette.Create(theme.CurrentColor).Map(mode == ThemeModelEnum.Dark);
            foreach (var label in recommendationLabels)
                Assert.Equal(palette.Fill, BrushColor(Assert.Single(label.GetVisualDescendants().OfType<Border>()).Background));

            foreach (var label in searchLabels.Take(2).Append(instanceLabel))
            {
                var border = Assert.Single(label.GetVisualDescendants().OfType<Border>());
                Assert.Equal(palette.LabelFill, BrushColor(border.Background));
                Assert.Equal(accentForeground, BrushColor(Assert.Single(label.GetVisualDescendants().OfType<TextBlock>()).Foreground));
            }
            Assert.Equal(palette.Fill, BrushColor(Assert.Single(searchLabels[2].GetVisualDescendants().OfType<Border>()).Background));
        }

        static void CheckTab(LeftSelectBarItem tab, Color foreground)
        {
            Assert.Equal(foreground, BrushColor(tab.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "PART_Text").Foreground));
            Assert.Equal(foreground, BrushColor(tab.GetVisualDescendants().OfType<FontIcon>().Single(icon => icon.Name == "PART_Icon").Foreground));
        }
    }

    private static void CheckSetupAccent(Window window, AccentThemeService theme, string configPath)
    {
        var steps = SetupRoot.StepRoot.Nodes!.Select(step => step.Content).ToList();
        var themeStep = steps.IndexOf(typeof(SetupStyle));
        Assert.True(themeStep >= 0);
        Assert.Equal(typeof(SetupAccent), steps[themeStep + 1]);
        Assert.Equal(typeof(SetupLayout), steps[themeStep + 2]);

        var setup = new SetupAccent(theme);
        window.Content = setup;
        window.UpdateLayout();
        var editor = Assert.IsType<PersonalizationColor>(setup.FindControl<ContentControl>("AccentEditor")!.Content);
        Assert.False(editor.FindControl<SettingCard>("ThemeCard")!.IsVisible);
        var presets = editor.FindControl<AccentPresetPicker>("ColorsView")!;
        Assert.Equal(AccentColor.Colors.Count, presets.Items.Count);
        Assert.IsType<WrapPanel>(Assert.Single(presets.GetVisualDescendants().OfType<WrapPanel>()));

        var system = editor.FindControl<CheckBox>("SystemAccent")!;
        system.IsChecked = false;
        system.IsChecked = true;
        Assert.True(new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.UseSystemAccentColor);
        Assert.Equal(-1, presets.SelectedIndex);

        presets.SelectedIndex = 16;
        var expected = Color.Parse("#0078D4");
        Assert.Equal(expected, theme.CurrentColor);
        var config = new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig;
        Assert.Equal("#0078D4", config.BaseAccentColor);
        Assert.False(config.UseSystemAccentColor);

        var adaptive = editor.FindControl<ToggleSwitch>("AdaptiveColors")!;
        adaptive.IsChecked = false;
        Assert.False(new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.UseAdaptiveAccentColors);

        Click(editor.FindControl<Button>("CustomButton")!);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var hex = editor.FindControl<TextBox>("HexInput")!;
        hex.Text = "#171C42";
        Assert.Equal(Color.Parse("#171C42"), theme.CurrentColor);
        Assert.Equal("#0078D4", new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.BaseAccentColor);
        Click(editor.FindControl<Button>("ConfirmColor")!);
        Assert.Equal("#171C42", new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.BaseAccentColor);

        var reopened = new SetupAccent(theme);
        window.Content = reopened;
        window.UpdateLayout();
        var reopenedEditor = Assert.IsType<PersonalizationColor>(reopened.FindControl<ContentControl>("AccentEditor")!.Content);
        Assert.Equal("#171C42", reopenedEditor.FindControl<TextBlock>("CurrentHex")!.Text);
        Assert.False(reopenedEditor.FindControl<ToggleSwitch>("AdaptiveColors")!.IsChecked);

    }

    private static Border Part(Button button, string name) =>
        button.GetVisualDescendants().OfType<Border>().Single(border => border.Name == name);

    private static Color BrushColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
