using Android.App;
using Android.Content.PM;

namespace BedrockBoot.Android;

[Activity(
    Label = "BedrockBoot",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : Avalonia.Android.AvaloniaMainActivity
{
}
