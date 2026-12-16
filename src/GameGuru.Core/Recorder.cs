using System.Globalization;
using System.IO;
using System.Text;

namespace GameGuru.Core;

/// <summary>Records a gaming session to CSV and produces an analysis report when stopped.</summary>
public sealed class Recorder
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly List<Snapshot> _snaps = [];
    readonly List<DateTime> _stallTimes = [];
    readonly List<(DateTime t, double ms)> _stalls = [];
    readonly List<(DateTime t, double ms)> _frames = [];
    StreamWriter? _csv;

    public bool Active { get; private set; }
    /// <summary>Set by the UI: whether gaming mode is on (recorded per sample).</summary>
    public volatile bool GamingModeOn;
    /// <summary>Set by the UI: why frame capture is not running (shown in the report).</summary>
    public volatile string FrameStatus = "";
    /// <summary>Set by the UI while the game runs: frame-event diagnostics.</summary>
    public volatile string FrameDiag = "";
    int _gamingSecs;
    public DateTime Started { get; private set; }
    public string Folder { get; private set; } = "";
    public int Samples => _snaps.Count;
    public int StallCount => _stalls.Count;
    public int FrameCount => _frames.Count;

    public static string SessionsDir => Path.Combine(Settings.DataDir, "sessions");

    public void Start()
    {
        _snaps.Clear(); _stallTimes.Clear(); _stalls.Clear(); _frames.Clear(); _gamingSecs = 0; _procStarts.Clear();
        _starts = new ProcessStartWatcher();
        Started = DateTime.Now;
        Folder = Path.Combine(SessionsDir, Started.ToString("yyyy-MM-dd_HH-mm-ss"));
        Directory.CreateDirectory(Folder);
        _csv = new StreamWriter(Path.Combine(Folder, "samples.csv"), false, Encoding.UTF8);
        _csv.WriteLine("time,cpu_pct,cpu_maxcore_pct,cpu_mhz,cpu_temp,cpu_w,dpc_pct,isr_pct,ram_used_gb,standby_gb,commit_pct,page_reads_s," +
                       "disk_r_mbs,disk_w_mbs,disk_lat_ms,net_down_mbit,net_up_mbit,ping_ms,jitter_ms,loss_pct," +
                       "gpu_pct,gpu_temp,gpu_fan,gpu_mhz,gpu_w,vram_used_mb,vram_total_mb,gpu_shared_mb,pcie_gen,gpu_limits," +
                       "game,game_vram_mb,game_shared_mb,game_ram_mb,game_cpu_pct,stalls,worst_stall_ms,fps,avg_frame_ms,max_frame_ms,frame_spikes,top_procs,gaming_mode,game_gpu_pct,sensors_off,router_ping_ms,router_loss_pct,nic_errors,tcp_retrans_s");
        Active = true;
    }

    readonly object _lock = new();
    ProcessStartWatcher? _starts;
    readonly List<(DateTime when, string name, int pid, string parent)> _procStarts = [];

    public void OnTick(TickData d)
    {
        lock (_lock) OnTickLocked(d);
    }

    void OnTickLocked(TickData d)
    {
        if (!Active) return;
        if (_starts != null) _procStarts.AddRange(_starts.Drain());
        var s = d.Snap;
        _snaps.Add(s);
        foreach (var st in d.Stalls) { _stalls.Add(st); _stallTimes.Add(st.when); }
        // spread the frames of this second over a time axis using their own durations
        double total = d.Frames.Sum();
        var t = s.Time.AddMilliseconds(-total);
        foreach (var ms in d.Frames) { t = t.AddMilliseconds(ms); _frames.Add((t, ms)); }

        string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.##", Inv);
        _csv?.WriteLine(string.Join(",",
            s.Time.ToString("HH:mm:ss", Inv), F(s.CpuPct), F(s.CpuMaxCorePct), F(s.CpuClockMHz), F(s.CpuTempC), F(s.CpuPowerW),
            F(s.DpcPct), F(s.IsrPct), F(s.RamUsedGB), F(s.StandbyGB), F(s.CommitPct), F(s.HardFaultsPerSec),
            F(s.DiskReadMBs), F(s.DiskWriteMBs), F(s.DiskLatencyMs), F(s.NetDownMbit), F(s.NetUpMbit), F(s.PingMs), F(s.JitterMs), F(s.LossPct),
            F(s.GpuPct), F(s.GpuTempC), F(s.GpuFanPct), F(s.GpuClockMHz), F(s.GpuPowerW), F(s.VramUsedMB), F(s.VramTotalMB), F(s.SharedGpuMemMB),
            s.PcieGen, Q(s.GpuLimits), s.GameRunning ? 1 : 0, F(s.GameVramMB), F(s.GameSharedMB), F(s.GameRamMB), F(s.GameCpuPct),
            s.Stalls, F(s.WorstStallMs), F(s.Fps), F(s.AvgFrameMs), F(s.MaxFrameMs), s.FrameSpikes, Q(s.TopProcs), GamingModeOn ? 1 : 0, F(s.GameGpuPct), s.SensorsOff ? 1 : 0, F(s.RouterPingMs), F(s.RouterLossPct), F(s.NicErrors), F(s.TcpRetransPerSec)));
        if (GamingModeOn) _gamingSecs++;
        if (_snaps.Count % 10 == 0) _csv?.Flush();
    }

    /// <summary>Re-runs the analysis on a saved session folder (samples.csv) with the current rules.</summary>
    public static string Reanalyze(string folder)
    {
        var lines = File.ReadAllLines(Path.Combine(folder, "samples.csv"));
        var head = lines[0].Split(',');
        int Col(string n) => Array.IndexOf(head, n);
        var day = Directory.GetCreationTime(folder).Date;
        var snaps = new List<Snapshot>();
        foreach (var line in lines.Skip(1))
        {
            // split on commas outside quotes
            var cells = new List<string>(); var cur = new StringBuilder(); bool q = false;
            foreach (char ch in line) { if (ch == '"') q = !q; else if (ch == ',' && !q) { cells.Add(cur.ToString()); cur.Clear(); } else cur.Append(ch); }
            cells.Add(cur.ToString());
            string S(string n) { int i = Col(n); return i >= 0 && i < cells.Count ? cells[i] : ""; }
            double D(string n) => double.TryParse(S(n), NumberStyles.Float, Inv, out var v) ? v : double.NaN;
            var t = day + TimeSpan.Parse(S("time"), Inv);
            snaps.Add(new Snapshot
            {
                Time = t, CpuPct = D("cpu_pct"), CpuMaxCorePct = D("cpu_maxcore_pct"), CpuClockMHz = D("cpu_mhz"), CpuTempC = D("cpu_temp"),
                DpcPct = D("dpc_pct"), IsrPct = D("isr_pct"), RamUsedGB = D("ram_used_gb"), RamTotalGB = 128, HardFaultsPerSec = D("page_reads_s"),
                DiskLatencyMs = D("disk_lat_ms"), PingMs = D("ping_ms"), JitterMs = D("jitter_ms"), LossPct = D("loss_pct"),
                GpuPct = D("gpu_pct"), GpuTempC = D("gpu_temp"), VramUsedMB = D("vram_used_mb"), VramTotalMB = D("vram_total_mb"),
                PcieGen = (int)(double.IsNaN(D("pcie_gen")) ? 0 : D("pcie_gen")), GpuLimits = S("gpu_limits"),
                GameRunning = S("game") == "1", GameVramMB = D("game_vram_mb"), GameSharedMB = D("game_shared_mb"), GameRamMB = D("game_ram_mb"),
                GameCpuPct = D("game_cpu_pct"), GameGpuPct = D("game_gpu_pct"), RouterPingMs = D("router_ping_ms"), RouterLossPct = double.IsNaN(D("router_loss_pct")) ? 0 : D("router_loss_pct"), NicErrors = double.IsNaN(D("nic_errors")) ? 0 : D("nic_errors"), TcpRetransPerSec = double.IsNaN(D("tcp_retrans_s")) ? 0 : D("tcp_retrans_s"), Stalls = (int)(double.IsNaN(D("stalls")) ? 0 : D("stalls")),
                WorstStallMs = double.IsNaN(D("worst_stall_ms")) ? 0 : D("worst_stall_ms"), TopProcs = S("top_procs"),
            });
            if (double.IsNaN(snaps[^1].RamUsedGB)) snaps[^1].RamUsedGB = 0;
        }
        return Analyzer.ToText(Analyzer.Analyze(snaps));
    }

    /// <summary>
    /// Frames delivered in bursts (one long gap, then several frames within ~1 ms) mean the game
    /// renders far fewer real frames than the FPS counter shows: typically (dynamic) frame generation
    /// at a high multiplier. Checked per minute so a "smooth round, then bursts" pattern is visible.
    /// </summary>
    static List<Finding> BurstFindings(List<(DateTime t, double ms)> frames)
    {
        var f = new List<Finding>();
        if (frames.Count < 600) return f;
        var bad = new List<string>();
        double worstReal = 0;
        foreach (var g in frames.GroupBy(x => new DateTime(x.t.Year, x.t.Month, x.t.Day, x.t.Hour, x.t.Minute, 0)))
        {
            var ms = g.Select(x => x.ms).ToList();
            if (ms.Count < 300) continue;
            double tiny = ms.Count(m => m < 2) / (double)ms.Count;
            if (tiny < 0.4) continue;
            var gaps = ms.Where(m => m >= 2).ToList();
            double gap = FrameMonitor.Median(gaps);
            double realFps = 1000.0 / Math.Max(1, gaps.Average());
            worstReal = worstReal == 0 ? realFps : Math.Min(worstReal, realFps);
            bad.Add($"{g.Key:HH:mm} (~{realFps:0} real fps, bursts every {gap:0} ms)");
        }
        if (bad.Count > 0)
            f.Add(new(Severity.Bad, $"Frames arrive in bursts: only ~{worstReal:0} real frames per second",
                "The FPS counter looks fine, but frames come in bursts (one long gap, then several within 1 ms), so what you see is far choppier. " +
                "This is the signature of (dynamic) frame generation at a high multiplier. Turn off Dynamic Frame Generation / Frame Generation in BF6. " +
                "Minutes affected: " + string.Join(", ", bad.Take(8))));
        return f;
    }

    /// <summary>Programs that keep starting during the session, especially on a fixed rhythm.</summary>
    internal static List<Finding> ProcessStartFindings(List<(DateTime when, string name, int pid, string parent)> starts, double minutes)
    {
        var f = new List<Finding>();
        if (minutes <= 0) return f;
        foreach (var g in starts.GroupBy(p => p.name, StringComparer.OrdinalIgnoreCase)
                                .Where(g => g.Count() >= 4).OrderByDescending(g => g.Count()).Take(5))
        {
            var times = g.Select(p => p.when).OrderBy(t => t).ToList();
            bool ours = g.Any(p => p.parent is "GameGuru" or "GamerGuru");
            if ((times[^1] - times[0]).TotalSeconds < 15)
            {
                // all starts in one short burst (e.g. an updater check at game launch): not a rhythm
                f.Add(new(Severity.Info, $"{g.Key} started {g.Count()}x in one burst at {times[0]:HH:mm:ss}",
                    $"Started by {string.Join(", ", g.Select(p => p.parent).Distinct().Take(2))}; a one-off at that moment, not a repeating cause."));
                continue;
            }
            double? per = Analyzer.Period(times);
            string by = string.Join(", ", g.GroupBy(p => p.parent).OrderByDescending(x => x.Count()).Take(2).Select(x => x.Key));
            if (per is double p)
                f.Add(new(Severity.Bad, $"{g.Key} starts every ~{p:0.#} s ({g.Count()}x, started by {by}){(ours ? " — GameGuru helper" : "")}",
                    "A program relaunching on a timer causes a hitch each time (process start + Defender scan). " +
                    "Find out why it restarts (sign-in loop, crash, updater) or close/uninstall the program that starts it."));
            else if (g.Count() / minutes > 2)
                f.Add(new(Severity.Warn, $"{g.Key} started {g.Count()} times in {minutes:0.#} min (by {by})",
                    "Frequent process starts cost CPU time and Defender scans while you play."));
        }
        if (starts.Count > 0 && f.Count == 0)
            f.Add(new(Severity.Good, $"No programs relaunching ({starts.Count} process starts in {minutes:0.#} min)",
                "Nothing kept starting on a timer during the recording. See process-starts.csv for the full list."));
        return f;
    }

    static string Q(string v) => "\"" + v.Replace("\"", "'") + "\"";

    /// <summary>Stops recording, writes stalls/frames CSV + report.txt, returns the report text.</summary>
    public string Stop()
    {
        lock (_lock)
        {
            Active = false;
            _csv?.Dispose();
            _csv = null;
            if (_starts != null) { Thread.Sleep(1500); _procStarts.AddRange(_starts.Drain(all: true)); _starts.Dispose(); _starts = null; }
        }

        File.WriteAllLines(Path.Combine(Folder, "stalls.csv"),
            new[] { "time,ms" }.Concat(_stalls.Select(x => $"{x.t:HH:mm:ss.fff},{x.ms.ToString("0.0", Inv)}")));
        if (_frames.Count > 0)
            File.WriteAllLines(Path.Combine(Folder, "frames.csv"),
                new[] { "time,frame_ms" }.Concat(_frames.Select(x => $"{x.t:HH:mm:ss.fff},{x.ms.ToString("0.00", Inv)}")));

        // exact frame-spike times, judged against the median of their neighbourhood
        var spikeTimes = new List<DateTime>();
        for (int i = 0; i < _frames.Count; i += 600)
        {
            var chunk = _frames.Skip(i).Take(600).ToList();
            double med = FrameMonitor.Median(chunk.Select(c => c.ms).ToList());
            spikeTimes.AddRange(chunk.Where(c => FrameMonitor.IsSpike(c.ms, med)).Select(c => c.t));
        }

        var sb = new StringBuilder();
        var dur = _snaps.Count > 0 ? _snaps[^1].Time - _snaps[0].Time : TimeSpan.Zero;
        sb.AppendLine($"GameGuru session report  {Started:yyyy-MM-dd HH:mm}   duration {dur:hh\\:mm\\:ss}");
        sb.AppendLine(new string('-', 70));
        if (_snaps.Any(x => x.SensorsOff)) sb.AppendLine("Sensor polling: OFF (low-impact recording: no CPU temperature/fans, no NVIDIA polling)");
        sb.AppendLine(_snaps.Count == 0 ? "" : $"Gaming mode: {(_gamingSecs == 0 ? "off" : _gamingSecs >= _snaps.Count ? "on" : $"on for {_gamingSecs} of {_snaps.Count} s")}");
        if (_frames.Count > 100)
        {
            var ft = _frames.Select(f => f.ms).OrderByDescending(x => x).ToArray();
            double avg = 1000.0 / ft.Average();
            double low1 = 1000.0 / ft.Take(Math.Max(1, ft.Length / 100)).Average();
            double low01 = 1000.0 / ft.Take(Math.Max(1, ft.Length / 1000)).Average();
            sb.AppendLine($"FPS avg {avg:0}   1% low {low1:0}   0.1% low {low01:0}   worst frame {ft[0]:0} ms   spikes {spikeTimes.Count}");
        }
        else sb.AppendLine("Frame times: not captured — " + (FrameStatus.Length > 0 ? FrameStatus : "game not running") + ".");
        if (FrameDiag.Length > 0) sb.AppendLine("Frame events seen: " + FrameDiag);
        sb.AppendLine($"System stalls ≥{StallDetector.ThresholdMs:0} ms: {_stalls.Count}" +
                      (_stalls.Count > 0 ? $"   worst {_stalls.Max(x => x.ms):0} ms" : ""));
        if (_snaps.Count > 0)
        {
            bool off = _snaps.Any(x => x.SensorsOff);
            string Mx(IEnumerable<double> v, string unit) { var l = v.Where(x => !double.IsNaN(x)).ToList(); return l.Count == 0 ? (off ? "off" : "n/a") : l.Max().ToString("0") + unit; }
            sb.AppendLine($"Peaks: CPU {Mx(_snaps.Select(s => s.CpuPct), "%")}  core {Mx(_snaps.Select(s => s.CpuMaxCorePct), "%")}  CPU temp {Mx(_snaps.Select(s => s.CpuTempC), " °C")}  " +
                          $"GPU {Mx(_snaps.Select(s => s.GpuPct), "%")}  GPU temp {Mx(_snaps.Select(s => s.GpuTempC), " °C")}  VRAM {Mx(_snaps.Select(s => s.VramUsedMB), " MB")}  " +
                          $"disk {Mx(_snaps.Select(s => s.DiskLatencyMs), " ms")}  ping {Mx(_snaps.Select(s => s.PingMs), " ms")}");
        }
        sb.AppendLine();
        File.WriteAllLines(Path.Combine(Folder, "process-starts.csv"),
            new[] { "time,process,pid,started_by" }.Concat(_procStarts.Select(p => $"{p.when:HH:mm:ss.fff},{p.name},{p.pid},{p.parent}")));
        var findings = ProcessStartFindings(_procStarts, _snaps.Count / 60.0);
        findings.AddRange(BurstFindings(_frames));
        findings.AddRange(Analyzer.Analyze(_snaps, _stallTimes, _frames.Count > 0 ? spikeTimes : null));
        if (findings.Any(x => x.Severity >= Severity.Warn))
            findings.RemoveAll(x => x.Title == "No problems detected");
        sb.Append(Analyzer.ToText(findings.OrderByDescending(x => x.Severity)));
        sb.AppendLine($"Files: {Folder}");

        string report = sb.ToString();
        File.WriteAllText(Path.Combine(Folder, "report.txt"), report);
        return report;
    }
}
