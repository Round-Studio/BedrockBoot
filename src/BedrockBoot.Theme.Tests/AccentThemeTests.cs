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
using Avalonia.Styling;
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
using OnePointUI.Avalonia.Converters;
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
        Resources["Shared.Action.Cancel"] = "Cancel";
        Resources["Shared.Action.Close"] = "Close";
        Resources["Settings.Color.Preview.Dialog.Title"] = "Preview button";
        Resources["Settings.Color.Preview.Dialog.Message"] = "This button is only here to preview its appearance.";
        Resources["Settings.Color.Custom"] = "Custom color";
        Resources["Settings.Color.Presets"] = "Preset colors";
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
    public async Task SettingsPagePreviewsCancelsAndPersistsAccent()
    {
        var path = Path.GetTempFileName();
        try
        {
            var config = new ConfigEntity<ConfigEntry>(path);
            var theme = new AccentThemeService(Application.Current!, config);
            theme.Apply();
            var page = new PersonalizationColor(theme);
            var host = new DialogHost();
            DialogHost.SetHost(host);
            var window = new Window { Content = new Panel { Children = { page, host } }, Width = 850, Height = 900 };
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
                var presetsTitle = page.FindControl<TextBlock>("PresetsTitle")!;
                Assert.Equal("Preset colors", presetsTitle.Text);
                Assert.True(presetsTitle.TranslatePoint(default, page)!.Value.Y < presets.TranslatePoint(default, page)!.Value.Y);
                var source = page.FindControl<ComboBox>("AccentSource")!;
                Assert.Same(page.FindControl<ComboBoxItem>("CustomAccentOption"), source.SelectedItem);
                var sourcePointer = source.TranslatePoint(new Point(source.Bounds.Width / 2, source.Bounds.Height / 2), window)!.Value;
                window.MouseDown(sourcePointer, MouseButton.Left);
                window.MouseUp(sourcePointer, MouseButton.Left);
                Assert.True(source.IsDropDownOpen);
                Assert.True(accentExpander.IsExpanded);
                source.IsDropDownOpen = false;
                var recent = page.FindControl<AccentPresetPicker>("RecentColorsView")!;
                Assert.False(recent.IsEffectivelyVisible);
                var original = theme.BaseColor;
                presets.SelectedIndex = 16;
                Assert.Null(Assert.IsType<Border>(Assert.IsType<ItemViewItem>(presets.SelectedItem).Content).Child);
                var blue = Color.Parse("#0078D4");
                Assert.Equal(blue, theme.CurrentColor);
                Assert.NotEqual(original, theme.CurrentColor);
                Assert.True(recent.IsEffectivelyVisible);
                Assert.Single(recent.Items);
                Assert.Equal(blue, recent.SelectedColor);

                var lightSample = page.FindControl<AccentThemePreview>("LightPreview")!;
                var darkSample = page.FindControl<AccentThemePreview>("DarkPreview")!;
                var previews = new[] { lightSample, darkSample };
                var buttons = previews.SelectMany(sample => sample.GetVisualDescendants()
                    .OfType<Button>().Where(button => Equals(button.Content, "OK") || Equals(button.Content, "Cancel"))).ToArray();
                var lightButton = buttons.Single(button => Equals(button.Content, "OK") && button.ActualThemeVariant == ThemeVariant.Light);
                var darkButton = buttons.Single(button => Equals(button.Content, "OK") && button.ActualThemeVariant == ThemeVariant.Dark);
                var lightCancel = buttons.Single(button => Equals(button.Content, "Cancel") && button.ActualThemeVariant == ThemeVariant.Light);
                var darkCancel = buttons.Single(button => Equals(button.Content, "Cancel") && button.ActualThemeVariant == ThemeVariant.Dark);
                Assert.DoesNotContain("Accent", lightCancel.Classes);
                Assert.DoesNotContain("Accent", darkCancel.Classes);
                Assert.Equal(BrushColor((IBrush)lightSample.Resources["SurfaceControlBrush"]!), BrushColor(lightCancel.Background));
                Assert.Equal(BrushColor((IBrush)darkSample.Resources["SurfaceControlBrush"]!), BrushColor(darkCancel.Background));
                Assert.NotEqual(BrushColor(lightCancel.Background), BrushColor(darkCancel.Background));
                Assert.All(buttons, button =>
                {
                    Assert.Equal(34, button.Bounds.Height);
                    Assert.True(button.IsEffectivelyEnabled);
                });
                var lightToggle = lightSample.FindControl<ToggleSwitch>("ButtonsToggle")!;
                var darkToggle = darkSample.FindControl<ToggleSwitch>("ButtonsToggle")!;
                Assert.True(lightToggle.IsChecked);
                Assert.True(darkToggle.IsChecked);
                var lightRoles = AccentPalette.Create(blue).Map(false);
                Part(lightButton, "EffectBorder").Transitions = null;
                adaptive.IsChecked = true;
                Assert.Equal(lightRoles.Fill, BrushColor(lightButton.Background));
                Assert.Equal(Colors.White, BrushColor(lightButton.Foreground));
                Assert.Equal(Colors.White, BrushColor(Assert.Single(lightButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                Assert.Equal(Colors.Black, BrushColor(Assert.Single(darkButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                Assert.Equal(Colors.Black, BrushColor(darkButton.Foreground));
                Assert.NotEqual(BrushColor(lightButton.Background), BrushColor(darkButton.Background));
                lightToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                Assert.False(darkToggle.IsChecked);
                Assert.All(buttons, button => Assert.False(button.IsEffectivelyEnabled));
                Click(lightButton);
                Assert.False(host.IsVisible);
                Assert.True(lightToggle.IsEffectivelyEnabled);
                Assert.True(darkToggle.IsEffectivelyEnabled);
                Assert.Equal(lightRoles.DisabledForeground, BrushColor(lightButton.Foreground));
                Assert.Equal(lightRoles.Disabled, BrushColor(Part(lightButton, "EffectBorder").Background));

                darkToggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Assert.True(lightToggle.IsChecked);
                Assert.All(buttons, button => Assert.True(button.IsEffectivelyEnabled));

                Assert.True(adaptive.IsChecked);
                adaptive.IsChecked = false;
                Assert.False(new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.UseAdaptiveAccentColors);
                Assert.Equal(blue, BrushColor(Assert.IsAssignableFrom<IBrush>(Application.Current!.Resources["AccentBackgroundBrush"])));
                Assert.Equal(blue, BrushColor(lightButton.Background));
                Assert.Equal(blue, BrushColor(darkButton.Background));
                var defaultForeground = GreyLevelToForegroundConverter.Convert(darkButton.Background);
                Assert.Equal(BrushColor(defaultForeground), BrushColor(Assert.Single(darkButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                theme.Preview(Colors.Red);
                Assert.Equal(Colors.Red, BrushColor(Assert.IsAssignableFrom<IBrush>(Application.Current.Resources["AccentBackgroundBrush"])));
                theme.Preview(null);
                Assert.Equal(blue, theme.BaseColor);

                adaptive.IsChecked = true;
                Assert.True(new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.UseAdaptiveAccentColors);
                Assert.Equal(blue, theme.CurrentColor);
                Assert.Equal(lightRoles.Fill, BrushColor(Assert.IsAssignableFrom<IBrush>(lightSample.Resources["AccentBackgroundBrush"])));
                var themeResources = Application.Current.Resources;
                var selection = BrushColor(Assert.IsAssignableFrom<IBrush>(themeResources["AccentBackgroundOpacityBrush"]));
                var linkHover = BrushColor(Assert.IsAssignableFrom<IBrush>(themeResources["PrimaryAccentForegroundHoverBrush"]));
                theme.Preview(Colors.Red);
                Assert.NotEqual(selection, BrushColor(Assert.IsAssignableFrom<IBrush>(themeResources["AccentBackgroundOpacityBrush"])));
                Assert.NotEqual(linkHover, BrushColor(Assert.IsAssignableFrom<IBrush>(themeResources["PrimaryAccentForegroundHoverBrush"])));
                theme.Preview(null);
                Assert.Equal(Colors.Black, BrushColor(Assert.Single(darkButton.GetVisualDescendants().OfType<TextBlock>()).Foreground));
                Assert.Equal(lightRoles.Fill, BrushColor(lightButton.Background));

                Part(lightButton, "EffectBorder").Transitions = null;
                window.UpdateLayout();
                lightButton.BringIntoView();
                window.UpdateLayout();
                var pointer = lightButton.TranslatePoint(new Point(lightButton.Bounds.Width / 2,
                    lightButton.Bounds.Height / 2), window)!.Value;
                window.MouseMove(pointer);
                Assert.True(lightButton.IsPointerOver, $"Preview button at {pointer} in a {window.Bounds.Size} window");
                Assert.Equal(lightRoles.Hover, BrushColor(Part(lightButton, "EffectBorder").Background));
                window.MouseDown(pointer, MouseButton.Left);
                Assert.True(lightButton.IsPressed);
                Assert.Equal(lightRoles.Pressed, BrushColor(Part(lightButton, "EffectBorder").Background));
                window.MouseUp(pointer, MouseButton.Left);
                await CheckPreviewDialog(window, host);

                foreach (var previewButton in new[] { lightCancel, darkButton, darkCancel })
                {
                    Click(previewButton);
                    await CheckPreviewDialog(window, host);
                }
                Assert.Equal(blue, theme.CurrentColor);
                Assert.Equal("#0078D4", new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.BaseAccentColor);

                var customButton = page.FindControl<Button>("CustomButton")!;
                var editor = await OpenAccentEditor(customButton, window, host);
                var spectrum = editor.FindControl<ColorSpectrum>("Spectrum")!;
                Assert.NotNull(spectrum.GetVisualDescendants().OfType<Canvas>().SingleOrDefault(c => c.Name == "PART_InputTarget"));
                Assert.True(spectrum.IsEffectivelyVisible);
                Assert.Equal(255, spectrum.Color.A);
                var hex = editor.FindControl<TextBox>("HexInput")!;
                var confirm = editor.FindControl<Button>("ConfirmColor")!;
                var cancel = editor.FindControl<Button>("CancelColor")!;
                Assert.Equal(cancel.Bounds.Size, confirm.Bounds.Size);
                Assert.NotEqual(BrushColor(cancel.Background), BrushColor(confirm.Background));
                Assert.True(confirm.Bounds.Width >= 88 && confirm.Bounds.Height >= 34);
                Assert.True(presets.IsEffectivelyVisible);
                var model = editor.FindControl<ListBox>("ColorModelSelector")!;
                var channel1 = editor.FindControl<NumericUpDown>("Channel1")!;
                Assert.False(channel1.ShowButtonSpinner);
                Assert.True(channel1.GetVisualDescendants().OfType<TextBox>().Single().Bounds.Width >= 40);
                channel1.Value = 12;
                Assert.Equal(12, spectrum.Color.R);
                model.SelectedIndex = 1;
                channel1.Value = 180;
                Assert.Equal(180, spectrum.HsvColor.H);
                var hue = editor.FindControl<Slider>("Hue")!;
                var rail = hue.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "HueGradient");
                var gradient = Assert.IsType<LinearGradientBrush>(rail.Background);
                Assert.Equal(new[] { Colors.Red, Colors.Yellow, Colors.Lime, Colors.Cyan, Colors.Blue, Colors.Magenta, Colors.Red },
                    gradient.GradientStops.Select(stop => stop.Color));
                window.UpdateLayout();
                var railClick = rail.TranslatePoint(new Point(rail.Bounds.Width / 3, rail.Bounds.Height / 2), window)!.Value;
                window.MouseDown(railClick, MouseButton.Left);
                window.MouseUp(railClick, MouseButton.Left);
                Assert.InRange(spectrum.HsvColor.H, 114, 126);

                window.UpdateLayout();
                var track = hue.GetVisualDescendants().OfType<Track>().Single();
                Assert.Equal(hue.Orientation, track.Orientation);
                var thumb = track.Thumb!;
                var thumbOffset = new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2);
                var clickedPosition = thumb.TranslatePoint(thumbOffset, rail)!.Value.X / rail.Bounds.Width;
                Assert.InRange(clickedPosition, 0.31, 0.35);
                var thumbCenter = thumb.TranslatePoint(thumbOffset, window)!.Value;
                var target = rail.TranslatePoint(new Point(rail.Bounds.Width * 0.75, rail.Bounds.Height / 2), window)!.Value;
                window.MouseDown(thumbCenter, MouseButton.Left);
                window.MouseMove(target);
                window.UpdateLayout();
                Assert.InRange(spectrum.HsvColor.H, 264, 276);
                var draggedPosition = thumb.TranslatePoint(thumbOffset, rail)!.Value.X / rail.Bounds.Width;
                Assert.InRange(draggedPosition, 0.73, 0.77);
                window.MouseUp(target, MouseButton.Left);
                hue.Value = 45;
                Assert.Equal(45, spectrum.HsvColor.H);
                spectrum.HsvColor = new HsvColor(1, 90, 0.75, 0.5);
                Assert.Equal(spectrum.Color, theme.CurrentColor);
                model.SelectedIndex = 0;

                hex.Text = "#D2118A";
                Assert.Equal(Color.Parse("#D2118A"), spectrum.Color);
                Assert.Equal(spectrum.Color, theme.CurrentColor);
                Assert.Equal(blue, BrushColor(editor.FindControl<Border>("OriginalSwatch")!.Background));
                Assert.Equal(spectrum.Color, BrushColor(editor.FindControl<Border>("DraftSwatch")!.Background));
                Assert.Equal("#0078D4", new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.BaseAccentColor);
                hex.Text = "#D21";
                Assert.False(confirm.IsEnabled);
                model.SelectedIndex = 1;
                Assert.False(confirm.IsEnabled);
                hex.Text = "#D21XXX";
                Assert.False(confirm.IsEnabled);
                Click(confirm);
                Assert.Equal("#0078D4", config.Data.StyleConfig.BaseAccentColor);
                Click(cancel);
                Assert.Null(host.FindControl<ContentControl>("DialogBox")!.Content);
                Assert.Equal(blue, theme.CurrentColor);

                editor = await OpenAccentEditor(customButton, window, host);
                spectrum = editor.FindControl<ColorSpectrum>("Spectrum")!;
                hex = editor.FindControl<TextBox>("HexInput")!;
                spectrum.Color = Color.Parse("#1AF2C8");
                Assert.Equal("#1AF2C8", hex.Text);
                var escape = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
                hex.RaiseEvent(escape);
                Assert.True(escape.Handled);
                Assert.Null(host.FindControl<ContentControl>("DialogBox")!.Content);
                Assert.Equal(blue, theme.CurrentColor);

                editor = await OpenAccentEditor(customButton, window, host);
                hex = editor.FindControl<TextBox>("HexInput")!;
                hex.Text = "#1AF2C8";
                window.MouseDown(new Point(5, 5), MouseButton.Left);
                window.MouseUp(new Point(5, 5), MouseButton.Left);
                Assert.Null(host.FindControl<ContentControl>("DialogBox")!.Content);
                Assert.Equal(blue, theme.CurrentColor);

                editor = await OpenAccentEditor(customButton, window, host);
                hex = editor.FindControl<TextBox>("HexInput")!;
                hex.Text = "#1AF2C8";
                accentExpander.IsExpanded = false;
                Assert.Null(host.FindControl<ContentControl>("DialogBox")!.Content);
                Assert.Equal(blue, theme.CurrentColor);
                Assert.Equal("#0078D4", config.Data.StyleConfig.BaseAccentColor);
                accentExpander.IsExpanded = true;

                editor = await OpenAccentEditor(customButton, window, host);
                hex = editor.FindControl<TextBox>("HexInput")!;
                hex.Text = "#1AF2C8";
                Click(editor.FindControl<Button>("ConfirmColor")!);
                Assert.Null(host.FindControl<ContentControl>("DialogBox")!.Content);
                var fillBefore = BrushColor(lightButton.Background);
                Assert.Equal("#1AF2C8", config.Data.StyleConfig.BaseAccentColor);
                Assert.Equal(new[] { "#1AF2C8", "#0078D4" }, new ConfigEntity<ConfigEntry>(path).Data.StyleConfig.RecentAccentColors);
                Assert.Equal(2, recent.Items.Count);
                recent.SelectedIndex = 1;
                Assert.Equal(blue, theme.CurrentColor);
                Assert.Equal(new[] { "#0078D4", "#1AF2C8" }, config.Data.StyleConfig.RecentAccentColors);
                Assert.Equal(0, recent.SelectedIndex);
                recent.SelectedIndex = 1;
                Assert.Equal(Color.Parse("#1AF2C8"), theme.CurrentColor);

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
                Assert.Equal(new[] { "#1AF2C8", "#0078D4" }, reloaded.RecentAccentColors);

                CheckCompositeButtonContent(window, theme);
                CheckDialogsAndLabels(window, theme);
                CheckNavigationAndVersionLabels(window, theme);
                await CheckSetupAccent(window, theme, path, host);
            }
            finally
            {
                window.Close();
                DialogHost.SetHost(null);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void RecentAccentColorsMigrateAndKeepTheFiveMostRecentSelections()
    {
        var path = Path.GetTempFileName();
        try
        {
            var config = new ConfigEntity<ConfigEntry>(path);
            config.Data.StyleConfig.BaseAccentColor = "#aabbcc";
            var theme = new AccentThemeService(Application.Current!, config);
            Assert.Equal(new[] { "#AABBCC" }, theme.RecentColors);

            for (byte channel = 1; channel <= 6; channel++)
                theme.Commit(Color.FromRgb(channel, 0, 0));

            theme.Commit(Color.Parse("#030000"));
            var expected = new[] { "#030000", "#060000", "#050000", "#040000", "#020000" };
            var reloaded = new ConfigEntity<ConfigEntry>(path);
            Assert.Equal(expected, reloaded.Data.StyleConfig.RecentAccentColors);
            Assert.Equal(expected, new AccentThemeService(Application.Current!, reloaded).RecentColors);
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
        var tabs = new LeftSelectBar { Classes = { "DefaultSelection" }, Items = { firstTab, secondTab }, SelectedIndex = 0 };
        var search = new SearchItem(new SearchResultItemInfo
        {
            Name = "Minecraft",
            VersionTypeLabels = { "Beta", "UWP" },
            HeaderLabels = { "Loader" }
        });
        var recommendation = new SmallGameView();
        recommendation.SetLabels(new SearchResultItemInfo { VersionTypeLabels = { "Release", "GDK" } });
        var instanceLabel = new LabelBox { Text = "Preview", Classes = { "VersionMetadata" } };
        window.Content = new StackPanel { Children = { tabs, search, recommendation, instanceLabel } };
        window.UpdateLayout();
        foreach (var part in tabs.GetVisualDescendants().OfType<Control>()
                     .Where(control => control.Name is "PART_LayoutRoot" or "PART_Text" or "PART_Icon"))
            part.Transitions = null;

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
            CheckTab(firstTab, neutralForeground);
            CheckTab(secondTab, neutralForeground);
            var palette = AccentPalette.Create(theme.CurrentColor).Map(mode == ThemeModelEnum.Dark);
            var selectedTab = tabs.SelectedIndex == 0 ? firstTab : secondTab;
            var selectedBackground = selectedTab.GetVisualDescendants().OfType<Border>()
                .Single(border => border.Name == "PART_LayoutRoot");
            Assert.Equal(BrushColor((IBrush)Application.Current!.Resources["SurfaceSubtleHoverBrush"]!),
                BrushColor(selectedBackground.Background));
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

    private static async Task CheckSetupAccent(Window window, AccentThemeService theme, string configPath, DialogHost host)
    {
        var steps = SetupRoot.StepRoot.Nodes!.Select(step => step.Content).ToList();
        var themeStep = steps.IndexOf(typeof(SetupStyle));
        Assert.True(themeStep >= 0);
        Assert.Equal(typeof(SetupAccent), steps[themeStep + 1]);
        Assert.Equal(typeof(SetupLayout), steps[themeStep + 2]);

        var setup = new SetupAccent(theme);
        if (host.GetVisualParent() is Panel parent)
            parent.Children.Remove(host);
        window.Content = new Panel { Children = { setup, host } };
        window.UpdateLayout();
        var editor = Assert.IsType<PersonalizationColor>(setup.FindControl<ContentControl>("AccentEditor")!.Content);
        Assert.False(editor.FindControl<SettingCard>("ThemeCard")!.IsVisible);
        var presets = editor.FindControl<AccentPresetPicker>("ColorsView")!;
        Assert.Equal(AccentColor.Colors.Count, presets.Items.Count);
        Assert.IsType<WrapPanel>(Assert.Single(presets.GetVisualDescendants().OfType<WrapPanel>()));

        var source = editor.FindControl<ComboBox>("AccentSource")!;
        var system = editor.FindControl<ComboBoxItem>("SystemAccentOption")!;
        var custom = editor.FindControl<ComboBoxItem>("CustomAccentOption")!;
        Assert.Same(system, source.SelectedItem);
        source.SelectedItem = custom;
        Assert.False(new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.UseSystemAccentColor);
        Assert.Equal(Color.Parse("#1AF2C8"), theme.CurrentColor);
        source.SelectedItem = system;
        Assert.True(new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.UseSystemAccentColor);
        Assert.Equal(-1, presets.SelectedIndex);

        presets.SelectedIndex = 16;
        var expected = Color.Parse("#0078D4");
        Assert.Equal(expected, theme.CurrentColor);
        var config = new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig;
        Assert.Equal("#0078D4", config.BaseAccentColor);
        Assert.False(config.UseSystemAccentColor);
        Assert.Same(custom, source.SelectedItem);

        var adaptive = editor.FindControl<ToggleSwitch>("AdaptiveColors")!;
        adaptive.IsChecked = false;
        Assert.False(new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.UseAdaptiveAccentColors);

        var colorEditor = await OpenAccentEditor(editor.FindControl<Button>("CustomButton")!, window, host);
        var hex = colorEditor.FindControl<TextBox>("HexInput")!;
        hex.Text = "#171C42";
        Assert.Equal(Color.Parse("#171C42"), theme.CurrentColor);
        Assert.Equal("#0078D4", new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.BaseAccentColor);
        Click(colorEditor.FindControl<Button>("ConfirmColor")!);
        Assert.Equal("#171C42", new ConfigEntity<ConfigEntry>(configPath).Data.StyleConfig.BaseAccentColor);

        await WaitForDialogClose(host);
        var reopened = new SetupAccent(theme);
        window.Content = reopened;
        window.UpdateLayout();
        var reopenedEditor = Assert.IsType<PersonalizationColor>(reopened.FindControl<ContentControl>("AccentEditor")!.Content);
        Assert.Equal("#171C42", reopenedEditor.FindControl<TextBlock>("CurrentHex")!.Text);
        Assert.False(reopenedEditor.FindControl<ToggleSwitch>("AdaptiveColors")!.IsChecked);
        Assert.Equal(Color.Parse("#171C42"), reopenedEditor.FindControl<AccentPresetPicker>("RecentColorsView")!.SelectedColor);

    }

    private static async Task<CustomAccentEditor> OpenAccentEditor(Button anchor, Window window, DialogHost host)
    {
        await WaitForDialogClose(host);
        Click(anchor);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.True(host.IsVisible);
        var dialog = Assert.Single(host.GetVisualDescendants().OfType<DialogBorder>());
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Name == "TitleBox" && text.Text == "Custom color");
        return Assert.Single(dialog.GetVisualDescendants().OfType<CustomAccentEditor>());
    }

    private static async Task CheckPreviewDialog(Window window, DialogHost host)
    {
        window.UpdateLayout();
        Assert.True(host.IsVisible);
        var dialog = Assert.Single(host.GetVisualDescendants().OfType<DialogContent>());
        var text = dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text);
        Assert.Contains("Preview button", text);
        Assert.Contains("This button is only here to preview its appearance.", text);
        var close = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Close"));
        Click(close);
        await WaitForDialogClose(host);
    }

    private static async Task WaitForDialogClose(DialogHost host)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (host.IsVisible)
            await Task.Delay(20, timeout.Token);
    }
    private static Border Part(Button button, string name) =>
        button.GetVisualDescendants().OfType<Border>().Single(border => border.Name == name);

    private static Color BrushColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
