using System.Globalization;
using GameGuru.App.Helpers;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

/// <summary>BF6 settings file presets and the NVIDIA bf6.exe driver profile.</summary>
public sealed partial class Bf6Page : Page
{
    private readonly Engine _engine = App.Current.Engine;
    private static Bf6Preset _preset = Bf6Preset.BestExperience;
    private Bf6Config? _bf6;
    private bool _loaded;

    public Bf6Page()
    {
        InitializeComponent();
        PresetChoice.SelectedIndex = _preset == Bf6Preset.BestExperience ? 0 : 1;
        Load(usePreset: false);
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(() => _loaded = true);
    }

    private static Style Res(string key) => (Style)Application.Current.Resources[key];

    /// <summary>Reads the BF6 file and builds the rows. <paramref name="usePreset"/> pre-selects the preset's values.</summary>
    private void Load(bool usePreset)
    {
        _bf6 = new Bf6Config(_preset);
        if (usePreset)
            foreach (var s in _bf6.Settings) s.Target = s.Recommended;
        bool running = Bf6Config.GameRunning(_engine.Settings.GameExe);

        PresetTitle.Text = _preset == Bf6Preset.BestExperience ? "Best experience" : "Smooth";
        PresetText.Text = _preset == Bf6Preset.BestExperience
            ? "CPU-heavy settings stay at Medium (the CPU is the limit), the graphics card's spare capacity goes into lighting, volumetrics, reflections and post-processing at Ultra, and blur effects are turned off. Frame generation stays off and the frame cap stays."
            : "Only CPU-heavy settings are lowered; GPU settings stay as they are.";

        if (_bf6.FilePath is null)
            Status(InfoBarSeverity.Warning, "BF6 settings file not found", "Start the game once so it creates Documents\\Battlefield 6\\settings.");
        else if (running)
            Status(InfoBarSeverity.Warning, "Battlefield 6 is running", "Close it first: the game rewrites this file when it exits.");
        else
        {
            int diff = _bf6.Settings.Count(s => !s.MatchesRecommended);
            if (diff == 0) Status(InfoBarSeverity.Success, "Your settings match this preset", "");
            else Status(InfoBarSeverity.Informational, $"{diff} setting(s) differ from the preset",
                usePreset ? "They are marked and filled in below. Check them, then select Apply changes." : "They are marked. Select Use preset to fill them in, then Apply changes.");
        }
        ApplyButton.IsEnabled = _bf6.FilePath is not null && !running;
        RestoreButton.IsEnabled = _bf6.HasBackup;

        Groups.Children.Clear();
        foreach (var group in _bf6.Settings.GroupBy(s => s.Group))
        {
            Groups.Children.Add(new TextBlock { Text = group.Key, Style = Res("SectionHeaderStyle") });
            var rows = new StackPanel { Spacing = 10 };
            rows.Children.Add(Row(new TextBlock { Text = "Setting", Style = Res("ColumnHeaderStyle") },
                                  new TextBlock { Text = "Now", Style = Res("ColumnHeaderStyle") },
                                  new TextBlock { Text = "New", Style = Res("ColumnHeaderStyle") }));
            foreach (var s in group) rows.Children.Add(SettingRow(s));
            Groups.Children.Add(new Border { Style = Res("CardStyle"), Child = rows });
        }
        LoadNvidia();
    }

    private void Status(InfoBarSeverity severity, string title, string message)
    {
        StatusInfo.Severity = severity;
        StatusInfo.Title = title;
        StatusInfo.Message = message;
        StatusInfo.IsOpen = true;
    }

    private static Grid Row(FrameworkElement a, FrameworkElement b, FrameworkElement c)
    {
        var g = new Grid { ColumnSpacing = 16 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        Grid.SetColumn(b, 1);
        Grid.SetColumn(c, 2);
        g.Children.Add(a);
        g.Children.Add(b);
        g.Children.Add(c);
        return g;
    }

    private Grid SettingRow(Bf6Setting s)
    {
        var label = new StackPanel { Spacing = 1 };
        label.Children.Add(new TextBlock { Text = s.Label });
        var impact = new TextBlock
        {
            Text = s.Impact + (!s.MatchesRecommended ? $"  ·  preset: {s.Display(s.Recommended)}" : ""),
            Style = Res("SecondaryTextStyle"),
        };
        if (!s.MatchesRecommended) impact.Foreground = Ui.Res("SystemFillColorCautionBrush");
        label.Children.Add(impact);

        var now = new TextBlock { Text = s.Display(s.Current), VerticalAlignment = VerticalAlignment.Center };

        FrameworkElement editor;
        if (s.Kind == Bf6Kind.Number)
        {
            var box = new NumberBox
            {
                Value = double.TryParse(s.Target, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Round(v) : 97,
                Minimum = 30, Maximum = 1000, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                Width = 120, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            };
            box.ValueChanged += (b, e) =>
            {
                if (double.IsNaN(e.NewValue)) { b.Value = e.OldValue; return; }
                s.Target = e.NewValue.ToString("0.000000", CultureInfo.InvariantCulture);
            };
            editor = box;
        }
        else
        {
            var combo = new ComboBox { ItemsSource = s.Options, Width = 170, VerticalAlignment = VerticalAlignment.Center };
            int idx = s.Index(s.Target);
            combo.SelectedIndex = idx >= 0 && idx < s.Options.Length ? idx : -1;
            combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) s.Target = combo.SelectedIndex.ToString(CultureInfo.InvariantCulture); };
            editor = combo;
        }
        return Row(label, now, editor);
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        _preset = PresetChoice.SelectedIndex == 1 ? Bf6Preset.Smooth : Bf6Preset.BestExperience;
        Load(usePreset: false);
    }

    private void OnUsePreset(object sender, RoutedEventArgs e) => Load(usePreset: true);
    private void OnReload(object sender, RoutedEventArgs e) => Load(usePreset: false);

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        if (_bf6 is null) return;
        if (Bf6Config.GameRunning(_engine.Settings.GameExe))
        {
            await Ui.MessageAsync("Close Battlefield 6 first", "The game rewrites its settings when it exits.");
            return;
        }
        try
        {
            int n = _bf6.Apply();
            _engine.Log($"[ok] BF6: {n} setting(s) changed (original kept as backup)");
            Load(usePreset: false);
            Status(InfoBarSeverity.Success, n == 0 ? "Nothing to change" : $"{n} setting(s) written",
                n == 0 ? "" : "Start BF6 and check with the Stutter recorder.");
        }
        catch (Exception ex) { await Ui.MessageAsync("The BF6 settings could not be written", ex.Message); }
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_bf6 is null) return;
        if (Bf6Config.GameRunning(_engine.Settings.GameExe))
        {
            await Ui.MessageAsync("Close Battlefield 6 first", "The game rewrites its settings when it exits.");
            return;
        }
        if (!await Ui.ConfirmAsync("Restore the original BF6 settings?", "Puts back the settings file as it was before GameGuru first changed it.", "Restore")) return;
        try
        {
            _bf6.RestoreOriginal();
            _engine.Log("[ok] BF6 settings restored to the original");
            Load(usePreset: false);
            Status(InfoBarSeverity.Success, "Original BF6 settings restored", "");
        }
        catch (Exception ex) { await Ui.MessageAsync("The BF6 settings could not be restored", ex.Message); }
    }

    // ------------------------------------------------------------------ NVIDIA

    private void LoadNvidia()
    {
        NvRows.Children.Clear();
        try
        {
            foreach (var st in NvTweaks.Read(_engine.Settings.GameExe))
            {
                var label = new StackPanel { Spacing = 1 };
                label.Children.Add(new TextBlock { Text = st.Tweak.Label + (st.Tweak.Global ? " (all games)" : "") });
                var why = new TextBlock { Text = st.Tweak.Why, Style = Res("SecondaryTextStyle") };
                if (!st.IsSet) why.Foreground = Ui.Res("SystemFillColorCautionBrush");
                label.Children.Add(why);
                var now = new TextBlock { Text = st.Current, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                var target = new TextBlock { Text = st.IsSet ? "✓ already set" : st.Tweak.ValueLabel, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                if (st.IsSet) target.Foreground = Ui.Res("SystemFillColorSuccessBrush");
                NvRows.Children.Add(Row(label, now, target));
            }
        }
        catch (Exception ex)
        {
            NvRows.Children.Add(new TextBlock { Text = "NVIDIA settings unavailable: " + ex.Message, Style = Res("SecondaryTextStyle") });
        }
        NvRestoreButton.IsEnabled = NvTweaks.HasRestore;
    }

    private async Task<bool> NeedAdminAsync()
    {
        if (Engine.IsAdmin) return false;
        await Ui.MessageAsync("Administrator rights needed", "The NVIDIA driver profile can only be changed by an administrator. Restart GameGuru and accept the Windows prompt.");
        return true;
    }

    private async void OnNvApply(object sender, RoutedEventArgs e)
    {
        if (await NeedAdminAsync()) return;
        try
        {
            NvTweaks.Apply(_engine.Settings.GameExe);
            _engine.Log("[ok] NVIDIA: bf6.exe profile updated (power: prefer maximum performance, shader cache unlimited)");
        }
        catch (Exception ex) { await Ui.MessageAsync("NVIDIA settings could not be changed", ex.Message); }
        LoadNvidia();
    }

    private async void OnNvRestore(object sender, RoutedEventArgs e)
    {
        if (await NeedAdminAsync()) return;
        try
        {
            NvTweaks.Restore(_engine.Settings.GameExe);
            _engine.Log("[ok] NVIDIA settings restored");
        }
        catch (Exception ex) { await Ui.MessageAsync("NVIDIA settings could not be restored", ex.Message); }
        LoadNvidia();
    }
}
