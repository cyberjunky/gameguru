using GameGuru.App.Controls;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

public sealed partial class MonitorPage : Page
{
    private readonly Engine _engine = App.Current.Engine;
    private readonly Dictionary<string, Tile> _tiles = [];
    private int _tick;

    public MonitorPage()
    {
        InitializeComponent();
        int i = 0;
        foreach (var (key, title) in new[] { ("cpu", "CPU"), ("gpu", "Graphics card"), ("vram", "Graphics memory (VRAM)"), ("ram", "Memory"),
                                             ("frames", "Game frame times"), ("stalls", "System stalls / driver latency"), ("disk", "Disk latency"), ("net", "Network") })
        {
            var t = new Tile(title);
            Grid.SetColumn(t, i % 4);
            Grid.SetRow(t, i / 4);
            i++;
            _tiles[key] = t;
            Tiles.Children.Add(t);
        }
        foreach (var k in new[] { "cpu", "gpu", "vram", "ram" }) _tiles[k].Chart.FixedMax = 100;

        AdminInfo.IsOpen = !Engine.IsAdmin;
        Look.RenderFindings(LiveFindings, new Finding[] { new(Severity.Info, "Collecting data…", "First results after about 10 seconds.") }, compact: true);
        ShowSummary();
        ShowUpdate();

        Loaded += (_, _) =>
        {
            _engine.Tick += OnTick;
            _engine.ModeChanged += ShowSummary;
            App.Current.Updates.Changed += ShowUpdate;
        };
        Unloaded += (_, _) =>
        {
            _engine.Tick -= OnTick;
            _engine.ModeChanged -= ShowSummary;
            App.Current.Updates.Changed -= ShowUpdate;
        };
    }

    private void ShowSummary()
    {
        var s = _engine.Settings;
        string game = _engine.GamePid is not null ? $"{s.GameExe} is running" : $"{s.GameExe} is not running";
        string mode = _engine.Optimizer.State.Active ? $"gaming mode on since {_engine.Optimizer.State.AppliedAt:HH:mm}" : "gaming mode off";
        Summary.Text = $"Updates every second. {game} · {mode}.";
    }

    private void ShowUpdate()
    {
        var u = App.Current.Updates;
        UpdateInfo.IsOpen = u.ShowOnHome;
        if (u.Available is { } v)
        {
            UpdateInfo.Severity = InfoBarSeverity.Informational;
            UpdateInfo.Title = $"GameGuru {v} is available";
            UpdateInfo.Message = $"You have version {Updater.Current}.";
        }
    }

    private void OnUpdateInfoClosed(InfoBar sender, InfoBarClosedEventArgs args) => App.Current.Updates.Dismiss();
    private async void OnShowUpdate(object sender, RoutedEventArgs e) => await App.Current.Updates.CheckAndShowAsync();

    private void OnRestartAsAdministrator(object sender, RoutedEventArgs e)
    {
        if (Program.RelaunchElevated()) App.Current.Exit();
    }

    private static string N(double v, string fmt, string unit = "") => double.IsNaN(v) ? "–" : v.ToString(fmt) + unit;

    private void OnTick(TickData d)
    {
        _tick++;
        var s = d.Snap;
        var hist = _engine.Monitor.History(120);
        var settings = _engine.Settings;
        SensorsNote.Visibility = settings.SensorPolling ? Visibility.Collapsed : Visibility.Visible;

        // CPU
        var cpuSev = s.CpuTempC > 90 ? Severity.Bad : s.CpuMaxCorePct > 95 ? Severity.Warn : Severity.Good;
        _tiles["cpu"].Set($"{s.CpuPct:0}%",
            $"busiest core {s.CpuMaxCorePct:0}% · {N(s.CpuClockMHz / 1000, "0.00", " GHz")} · {N(s.CpuTempC, "0", " °C")} · {N(s.CpuPowerW, "0", " W")}" +
            (s.Fans.Length > 0 ? "\n" + s.Fans : ""), cpuSev);
        _tiles["cpu"].Chart.SetValues([.. hist.Select(h => h.CpuPct)]);

        // GPU
        var gpuSev = s.GpuLimits.Contains("thermal") || s.GpuLimits.Contains("HW") || s.GpuLimits.Contains("brake") ? Severity.Bad
                   : s.GpuTempC > 83 ? Severity.Warn : Severity.Good;
        _tiles["gpu"].Set(N(s.GpuPct, "0", "%"),
            $"{N(s.GpuTempC, "0", " °C")} · fan {N(s.GpuFanPct, "0", "%")} · {N(s.GpuClockMHz, "0", " MHz")} · {N(s.GpuPowerW, "0")}/{N(s.GpuPowerLimitW, "0", " W")} · PCIe Gen{s.PcieGen}" +
            (s.GpuLimits.Length > 0 ? "\nlimited by: " + s.GpuLimits : ""), gpuSev);
        _tiles["gpu"].Chart.SetValues([.. hist.Select(h => h.GpuPct)]);

        // VRAM
        double vPct = s.VramTotalMB > 0 ? s.VramUsedMB / s.VramTotalMB * 100 : double.NaN;
        var vSev = vPct > 97 || s.GameSharedMB > 1500 ? Severity.Bad : vPct > 90 || s.GameSharedMB > 700 ? Severity.Warn : Severity.Good;
        _tiles["vram"].Set($"{N(s.VramUsedMB / 1024, "0.0")} / {N(s.VramTotalMB / 1024, "0")} GB",
            $"spilled to system RAM: {N(s.SharedGpuMemMB / 1024, "0.0", " GB")}" +
            (s.GameRunning ? $"\ngame: {N(s.GameVramMB / 1024, "0.0")} GB VRAM + {N(s.GameSharedMB / 1024, "0.0")} GB spilled" : ""), vSev);
        _tiles["vram"].Chart.SetValues([.. hist.Select(h => h.VramTotalMB > 0 ? h.VramUsedMB / h.VramTotalMB * 100 : 0)]);

        // RAM
        double free = s.RamTotalGB - s.RamUsedGB;
        _tiles["ram"].Set($"{s.RamUsedGB:0.0} / {s.RamTotalGB:0} GB",
            $"standby cache {s.StandbyGB:0} GB · commit {s.CommitPct:0}% · page reads {s.HardFaultsPerSec:0}/s" +
            (s.GameRunning ? $"\ngame uses {N(s.GameRamMB / 1024, "0.0")} GB" : ""),
            free < 4 ? Severity.Bad : s.HardFaultsPerSec > 300 ? Severity.Warn : Severity.Good);
        _tiles["ram"].Chart.SetValues([.. hist.Select(h => h.RamTotalGB > 0 ? h.RamUsedGB / h.RamTotalGB * 100 : 0)]);

        // Frames
        var ft = _tiles["frames"];
        int spikesMin = hist.Skip(Math.Max(0, hist.Count - 60)).Sum(h => h.FrameSpikes);
        if (s.Frames > 0)
            ft.Set($"{s.Fps:0} fps", $"avg {s.AvgFrameMs:0.0} ms · worst {s.MaxFrameMs:0} ms\nspikes last minute: {spikesMin}",
                spikesMin > 20 ? Severity.Bad : spikesMin > 5 ? Severity.Warn : Severity.Good);
        else
        {
            var mon = _engine.Monitor;
            string why = !Engine.IsAdmin ? "Frame times need administrator rights."
                       : !s.GameRunning ? $"Start {settings.GameExe}. Capture starts automatically."
                       : !settings.AutoFrameCapture ? "Automatic capture is off (Settings)."
                       : mon.FrameCaptureRunning ? "Waiting for frames…" : "Capture error: " + mon.FrameCaptureError;
            ft.Set("–", why, Severity.Info);
            if (s.GameRunning) _engine.Recorder.FrameStatus = why;
        }
        ft.Chart.SetValues([.. hist.Select(h => double.IsNaN(h.MaxFrameMs) ? 0 : h.MaxFrameMs)]);

        // Stalls
        var lastMin = hist.Skip(Math.Max(0, hist.Count - 60)).ToList();
        int stalls = lastMin.Sum(h => h.Stalls);
        double worst = lastMin.Count > 0 ? lastMin.Max(h => h.WorstStallMs) : 0;
        _tiles["stalls"].Set($"{stalls} / min",
            $"worst {worst:0} ms · DPC {s.DpcPct:0.00}% · ISR {s.IsrPct:0.00}%\n(PC froze ≥{StallDetector.ThresholdMs:0} ms; ideal is 0)",
            stalls > 10 || worst > 100 ? Severity.Bad : stalls > 3 || worst > 50 ? Severity.Warn : Severity.Good);
        _tiles["stalls"].Chart.SetValues([.. hist.Select(h => h.WorstStallMs)]);

        // Disk
        _tiles["disk"].Set($"{s.DiskLatencyMs:0.0} ms",
            $"read {s.DiskReadMBs:0.0} MB/s · write {s.DiskWriteMBs:0.0} MB/s · queue {s.DiskQueue:0}" +
            (double.IsNaN(s.NvmeTempC) ? "" : $" · SSD {s.NvmeTempC:0} °C"),
            s.DiskLatencyMs > 50 ? Severity.Bad : s.DiskLatencyMs > 20 ? Severity.Warn : Severity.Good);
        _tiles["disk"].Chart.SetValues([.. hist.Select(h => h.DiskLatencyMs)]);

        // Network
        _tiles["net"].Set(double.IsNaN(s.PingMs) ? "no reply" : $"{s.PingMs:0} ms",
            $"internet ({settings.PingTarget}): jitter {N(s.JitterMs, "0.0", " ms")} · loss {s.LossPct:0}%\n" +
            $"router: {(s.RouterPingMs < 1 ? "<1 ms" : N(s.RouterPingMs, "0", " ms"))} · loss {s.RouterLossPct:0}% · NIC errors {lastMin.Sum(h => h.NicErrors):0}/min\n" +
            $"↓ {s.NetDownMbit:0.0} ↑ {s.NetUpMbit:0.0} Mbit/s",
            s.LossPct > 5 || double.IsNaN(s.PingMs) || s.NicErrors > 0 ? Severity.Bad
            : s.LossPct > 1 || s.JitterMs > 15 || s.RouterLossPct > 1 ? Severity.Warn : Severity.Good);
        _tiles["net"].Chart.SetValues([.. hist.Select(h => double.IsNaN(h.PingMs) ? 0 : h.PingMs)]);

        // Live verdict every 5 s
        if (_tick % 5 == 1)
        {
            var findings = Analyzer.Analyze(hist).Where(f => f.Severity >= Severity.Warn || f.Severity == Severity.Good).Take(4).ToList();
            if (hist.Count < 10) findings = [new(Severity.Info, "Collecting data…", "First results after about 10 seconds.")];
            Look.RenderFindings(LiveFindings, findings, compact: true);
        }
        ShowSummary();
    }
}
