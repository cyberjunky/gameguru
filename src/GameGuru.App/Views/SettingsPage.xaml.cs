using GameGuru.App.Helpers;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly Engine _engine = App.Current.Engine;
    private Settings S => _engine.Settings;
    private bool _loaded;

    public SettingsPage()
    {
        InitializeComponent();
        GameExe.Text = S.GameExe;
        PingTarget.Text = S.PingTarget;
        AutoFrames.IsOn = S.AutoFrameCapture;
        Sensors.IsOn = S.SensorPolling;
        UpdatesSwitch.IsOn = S.CheckForUpdates;
        DataFolder.Text = $"Settings, recordings, logs and backups of changed settings are in {Settings.DataDir}." +
                          (Engine.IsAdmin ? " Only administrators can change them." : " Limited mode has its own settings.");
        VersionText.Text = $"Version {Updater.Current} · {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}" +
                           (Engine.IsAdmin ? " · administrator" : " · limited mode");
        ShowLastCheck();
        Loaded += async (_, _) =>
        {
            AutoStart.IsOn = await Task.Run(AutoStartTask.IsEnabled);
            DispatcherQueue.TryEnqueue(() => _loaded = true);
        };
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        S.AutoFrameCapture = AutoFrames.IsOn;
        S.SensorPolling = Sensors.IsOn;
        bool checkNow = UpdatesSwitch.IsOn && !S.CheckForUpdates;
        S.CheckForUpdates = UpdatesSwitch.IsOn;
        _engine.SaveSettings();
        if (checkNow) _ = App.Current.Updates.CheckIfDueAsync();
    }

    private void OnTextChanged(object sender, RoutedEventArgs e)
    {
        S.GameExe = string.IsNullOrWhiteSpace(GameExe.Text) ? "bf6.exe" : GameExe.Text.Trim();
        S.PingTarget = string.IsNullOrWhiteSpace(PingTarget.Text) ? "1.1.1.1" : PingTarget.Text.Trim();
        _engine.SaveSettings();
    }

    private async void OnAutoStartToggled(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        bool want = AutoStart.IsOn;
        if (!Engine.IsAdmin)
        {
            await Ui.MessageAsync("Administrator rights needed", "Starting with administrator rights is set up by an administrator. Restart GameGuru and accept the Windows prompt.");
            _loaded = false;
            AutoStart.IsOn = !want;
            _loaded = true;
            return;
        }
        AutoStart.IsEnabled = false;
        bool ok = await Task.Run(() => want ? AutoStartTask.Enable() : AutoStartTask.Disable());
        _engine.Log(ok ? (want ? "[ok] GameGuru starts with Windows (in the notification area, no prompt)" : "[ok] GameGuru no longer starts with Windows")
                       : "[--] could not change the Windows start-up task");
        _loaded = false;
        AutoStart.IsOn = await Task.Run(AutoStartTask.IsEnabled);
        _loaded = true;
        AutoStart.IsEnabled = true;
    }

    private void ShowLastCheck() => UpdatesText.Text = App.Current.Updates.LastCheck is { } last ? $"Last check: {Ui.When(last)}" : "Not checked yet";

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdatesBusy.IsActive = true;
        try { await App.Current.Updates.CheckAndShowAsync(); }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            UpdatesBusy.IsActive = false;
            ShowLastCheck();
        }
    }

    private void OnOpenData(object sender, RoutedEventArgs e) => Ui.ShowInExplorer(Settings.DataDir);

    private void OnEditSettings(object sender, RoutedEventArgs e)
    {
        _engine.SaveSettings();
        Ui.OpenTextFile(Path.Combine(Settings.DataDir, "settings.json"));
    }

    private void OnDonatePayPal(object sender, RoutedEventArgs e) => Ui.OpenLink(MainWindow.PayPalPage);
    private void OnSponsorGitHub(object sender, RoutedEventArgs e) => Ui.OpenLink(MainWindow.SponsorPage);

    private async void OnShowReleaseNotes(object sender, RoutedEventArgs e) => await Updater.ShowReleaseNotesAsync();

    private async void OnShowLicense(object sender, RoutedEventArgs e) =>
        await Ui.MessageAsync("License", await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "LICENSE.txt")));
}
