using GameGuru.App.Helpers;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

public sealed partial class RecorderPage : Page
{
    private readonly Engine _engine = App.Current.Engine;

    /// <summary>The last report, kept while the app runs so it is still there after visiting another page.</summary>
    private static string? _lastReport;

    public RecorderPage()
    {
        InitializeComponent();
#if DEBUG
        if (Demo.Page is not null)
        {
            _lastReport = Demo.Report();
            StateTitle.Text = "Recording saved";
        }
#endif
        if (_lastReport is not null) Report.Text = _lastReport;
        ShowState();
        Loaded += (_, _) => _engine.Tick += OnTick;
        Unloaded += (_, _) => _engine.Tick -= OnTick;
    }

    private void OnTick(TickData d) => ShowState();

    private void ShowState()
    {
        var rec = _engine.Recorder;
        if (rec.Active)
        {
            StateGlyph.Glyph = "";
            StateGlyph.Foreground = Ui.Res("SystemFillColorCriticalBrush");
            StateTitle.Text = $"Recording · {DateTime.Now - rec.Started:hh\\:mm\\:ss}";
            StateText.Text = $"{rec.Samples} samples · {rec.StallCount} system stalls · {rec.FrameCount:N0} frames captured" +
                             (rec.FrameStatus.Length > 0 ? " · " + rec.FrameStatus : "");
            RecordButton.Content = "Stop and analyse";
        }
        else
        {
            StateGlyph.Foreground = Ui.Res("AccentTextFillColorPrimaryBrush");
            RecordButton.Content = "Start recording";
            if (StateTitle.Text.StartsWith("Recording", StringComparison.Ordinal)) StateTitle.Text = "Not recording";
        }
    }

    private async void OnRecord(object sender, RoutedEventArgs e)
    {
        var rec = _engine.Recorder;
        if (!rec.Active)
        {
            rec.Start();
            _engine.Monitor.PrepareFrameCapture();
            Report.Text = "Recording… play a couple of rounds, then press Stop.";
            ShowState();
            return;
        }
        RecordButton.IsEnabled = false;
        StateTitle.Text = "Analysing…";
        try
        {
            _engine.Monitor.KeepFrameCapture = false;
            _lastReport = Report.Text = await Task.Run(rec.Stop);
            StateTitle.Text = "Recording saved";
            StateText.Text = rec.Folder;
        }
        catch (Exception ex)
        {
            Report.Text = "Could not finish the report: " + ex.Message;
            StateTitle.Text = "Not recording";
        }
        finally
        {
            RecordButton.IsEnabled = true;
            ShowState();
        }
    }

    private void OnOpenSessions(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Recorder.SessionsDir);
        Ui.ShowInExplorer(Recorder.SessionsDir);
    }
}
