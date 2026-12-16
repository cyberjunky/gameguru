using GameGuru.App.Controls;
using GameGuru.App.Helpers;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GameGuru.App.Views;

/// <summary>A row in the events list.</summary>
public sealed class EventRow(SysEvent e)
{
    public SysEvent Event { get; } = e;
    public Brush Brush => Look.For(Event.Severity);
    public string Glyph => Event.Hardware ? "" : Look.Glyph(Event.Severity);
    public string Level => Event.Hardware && Event.Level == "Info" ? "Notice" : Event.Level;
    public string TimeText => Event.Time.ToString("yyyy-MM-dd HH:mm");
    public string Source => Event.Source;
    public int Id => Event.Id;
    public string Text => Event.FirstLine;
}

/// <summary>Windows System + Application log with a priority filter, search, and clear (with backup).</summary>
public sealed partial class EventsPage : Page
{
    private static readonly int[] Days = [1, 7, 30, 90];
    private static List<SysEvent>? _events;   // kept while the app runs: reading the logs takes a few seconds
    private static int _eventsDays;
    private bool _loading, _ready;

    public EventsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            _ready = true;
            if (_events is null || _eventsDays != SelectedDays) await LoadAsync();
            else Filter();
        };
    }

    private int SelectedDays => Days[Math.Clamp(Period.SelectedIndex, 0, Days.Length - 1)];

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        Busy.IsActive = true;
        CountText.Text = "Reading the event logs…";
        try
        {
            int days = SelectedDays;
            _events = await Task.Run(() => SystemEvents.Read(days));
            _eventsDays = days;
            Filter();
        }
        catch (Exception ex) { CountText.Text = "The event logs could not be read: " + ex.Message; }
        finally
        {
            _loading = false;
            Busy.IsActive = false;
        }
    }

    private void Filter()
    {
        if (_events is null || !_ready) return;
        string q = Search.Text.Trim();
        int prio = Priority.SelectedIndex;
        var rows = _events.Where(e => prio switch
            {
                0 => e.Hardware,
                1 => e.Hardware || e.Level is "Critical" or "Error",
                2 => e.Hardware || e.Level is "Critical" or "Error" or "Warning",
                _ => true,
            })
            .Where(e => q.Length == 0
                        || e.Source.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || e.Id.ToString() == q
                        || e.Message.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || e.Hint.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(e => new EventRow(e))
            .ToList();
        List.ItemsSource = rows;

        int power = _events.Count(e => e.Source == "Microsoft-Windows-Kernel-Power" && e.Id == 41);
        CountText.Text = $"{rows.Count} of {_events.Count} events" + (power > 0 ? $" · {power} unexpected power loss(es)" : "");
    }

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Filter();
    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Filter();

    private async void OnPeriodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) await LoadAsync();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync();

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not EventRow r) return;
        var ev = r.Event;
        HintInfo.IsOpen = ev.Hint.Length > 0;
        HintInfo.Severity = Look.InfoBar(ev.Severity);
        HintInfo.Message = ev.Hint;
        Detail.Text = $"{ev.Time:yyyy-MM-dd HH:mm:ss}  ·  {ev.Log} log  ·  {ev.Source}  ·  ID {ev.Id}  ·  {ev.Level}\n\n{ev.Message}";
    }

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        if (!Engine.IsAdmin)
        {
            await Ui.MessageAsync("Administrator rights needed", "Only an administrator can clear the Windows event logs. Restart GameGuru and accept the Windows prompt.");
            return;
        }
        if (!await Ui.ConfirmAsync("Clear the Windows event logs?",
                "Empties the System and Application logs. A backup is saved first (Event Viewer can open it), so the history " +
                "of power cuts and crashes stays available, for example for hardware support. Afterwards only new events show here, " +
                "which makes it easy to see whether a fix helped.", "Clear logs", destructive: true)) return;
        try
        {
            var saved = await Task.Run(SystemEvents.ClearWithBackup);
            App.Current.Engine.Log($"[ok] Windows event logs cleared; backup: {string.Join(", ", saved.Select(Path.GetFileName))}");
            HintInfo.IsOpen = false;
            Detail.Text = "Logs cleared. Backups:\n" + string.Join("\n", saved);
        }
        catch (Exception ex) { await Ui.MessageAsync("The event logs could not be cleared", ex.Message); }
        await LoadAsync();
    }

    private void OnOpenBackups(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SystemEvents.BackupDir);
        Ui.ShowInExplorer(SystemEvents.BackupDir);
    }
}
