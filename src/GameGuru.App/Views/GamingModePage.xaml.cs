using GameGuru.App.Helpers;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

public sealed partial class GamingModePage : Page
{
    private readonly Engine _engine = App.Current.Engine;
    private bool _loaded;

    public GamingModePage()
    {
        InitializeComponent();
        AutoMode.IsOn = _engine.Settings.AutoGamingMode;
        foreach (var step in _engine.Optimizer.Actions)
        {
            var box = new CheckBox { IsChecked = step.Enabled, Tag = step };
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = step.Title, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = step.Detail, Style = (Style)Application.Current.Resources["SecondaryTextStyle"] });
            box.Content = text;
            box.Click += (_, _) =>
            {
                step.Enabled = box.IsChecked == true;
                _engine.Optimizer.SaveSteps();
            };
            Steps.Children.Add(box);
        }
        LogText.Text = string.Join("\n", _engine.LogLines.TakeLast(200));
        ShowMode();
        Loaded += (_, _) =>
        {
            _engine.ModeChanged += ShowMode;
            _engine.Logged += OnLogged;
            LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null, true);
            DispatcherQueue.TryEnqueue(() => _loaded = true);
            _ = UpdatePreviewAsync();
        };
        Unloaded += (_, _) =>
        {
            _engine.ModeChanged -= ShowMode;
            _engine.Logged -= OnLogged;
        };
    }

    private void OnLogged(string line)
    {
        LogText.Text = LogText.Text.Length == 0 ? line : LogText.Text + "\n" + line;
        LogScroll.UpdateLayout();
        LogScroll.ChangeView(null, LogScroll.ScrollableHeight, null, true);
    }

    private void ShowMode()
    {
        var state = _engine.Optimizer.State;
        Busy.IsActive = _engine.Busy;
        ApplyButton.IsEnabled = RestoreButton.IsEnabled = !_engine.Busy;
        ModeGlyph.Foreground = Ui.Res(state.Active ? "SystemFillColorSuccessBrush" : "TextFillColorSecondaryBrush");
        ModeTitle.Text = _engine.Busy ? "Working…" : state.Active ? "Gaming mode is on" : "Gaming mode is off";
        ModeText.Text = state.Active ? $"Since {state.AppliedAt:HH:mm}. Restore puts everything back." : "Windows runs normally.";
        ApplyButton.Content = state.Active ? "Apply again" : "Turn on";
        RestoreButton.Visibility = state.Active ? Visibility.Visible : Visibility.Collapsed;
        if (!_engine.Busy && _loaded) _ = UpdatePreviewAsync();
    }

    private async Task UpdatePreviewAsync()
    {
        var (apps, services) = await Task.Run(_engine.Optimizer.Preview);
        PreviewInfo.IsOpen = apps.Count + services.Count > 0;
        PreviewInfo.Message = (apps.Count > 0 ? $"Will be closed: {string.Join(", ", apps)}" : "") +
                              (apps.Count > 0 && services.Count > 0 ? "\n" : "") +
                              (services.Count > 0 ? $"Will be paused: {string.Join(", ", services)}" : "");
    }

    private async Task<bool> NeedAdminAsync()
    {
        if (Engine.IsAdmin) return false;
        if (await Ui.ConfirmAsync("Administrator rights needed", "Gaming mode changes services and Windows settings. Restart GameGuru as administrator?", "Restart as administrator")
            && Program.RelaunchElevated()) App.Current.Exit();
        return true;
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (await NeedAdminAsync()) return;
        await _engine.ApplyAsync();
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (await NeedAdminAsync()) return;
        await _engine.RestoreAsync();
    }

    private void OnAutoModeToggled(object sender, RoutedEventArgs e)
    {
        _engine.Settings.AutoGamingMode = AutoMode.IsOn;
        _engine.SaveSettings();
    }

    private async void OnPurge(object sender, RoutedEventArgs e)
    {
        if (await NeedAdminAsync()) return;
        _engine.Log(Core.Native.PurgeStandbyList() ? "[ok] standby memory cleared" : "[--] could not clear standby memory");
    }

    private void OnEditLists(object sender, RoutedEventArgs e)
    {
        _engine.SaveSettings();
        Ui.OpenTextFile(Path.Combine(Settings.DataDir, "settings.json"));
        _engine.Log("Edit AppsToClose / ServicesToStop, save, then restart GameGuru.");
    }

    private void OnOpenLog(object sender, RoutedEventArgs e) => Ui.OpenTextFile(Path.Combine(Settings.DataDir, "activity.log"));
}
