using System.Diagnostics;
using System.Text;
using GameGuru.Core;

namespace GameGuru.App.Services;

/// <summary>Diagnostic switches that run without a window and write a text file to %LocalAppData%\GameGuru.</summary>
public static class Cli
{
    /// <summary>Runs a switch if one is given and returns its exit code; null means: start the app.</summary>
    public static int? Run(string[] args)
    {
        try
        {
            bool applyBest = args.Contains("--apply-best");
            if (applyBest || args.Contains("--apply-recommended")) return Write("apply-result.txt", ApplyRecommended(applyBest));
            if (args.Contains("--trace-test")) return Write("trace-test.txt", TraceTest());
            if (args.Contains("--present-test")) return Write("present-test.txt", PresentTest());
            if (args.Contains("--watch-test")) return Write("watch-test.txt", WatchTest());
            if (args.Contains("--nv-dump")) return Write("nv-dump.txt", NvDrs.Dump(Settings.Load().GameExe));
            if (args.Contains("--events-test")) return Write("events-test.txt", EventsTest());
            if (args.Contains("--selftest")) return Write("selftest.txt", SelfTest());
            int re = Array.IndexOf(args, "--reanalyze");
            if (re >= 0 && re + 1 < args.Length)
            {
                string folder = args[re + 1];
                File.WriteAllText(Path.Combine(folder, "report-reanalyzed.txt"), Recorder.Reanalyze(folder), new UTF8Encoding(true));
                return 0;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Command line", ex);
            return 1;
        }
        return null;
    }

    private static int Write(string file, string text)
    {
        Directory.CreateDirectory(Settings.DataDir);
        File.WriteAllText(Path.Combine(Settings.DataDir, file), text, new UTF8Encoding(true));
        return 0;
    }

    /// <summary>BF6 preset + NVIDIA bf6.exe profile, without UI (NVIDIA needs admin).</summary>
    private static string ApplyRecommended(bool best)
    {
        var log = new StringBuilder();
        var s = Settings.Load();
        try
        {
            if (Bf6Config.GameRunning(s.GameExe)) log.AppendLine("BF6 is running: game settings skipped");
            else
            {
                var cfg = new Bf6Config(best ? Bf6Preset.BestExperience : Bf6Preset.Smooth);
                foreach (var x in cfg.Settings) x.Target = x.Recommended;
                log.AppendLine($"BF6: {cfg.Apply()} setting(s) changed in {cfg.FilePath}");
            }
        }
        catch (Exception ex) { log.AppendLine("BF6 error: " + ex.Message); }
        try { NvTweaks.Apply(s.GameExe); log.AppendLine("NVIDIA: applied"); }
        catch (Exception ex) { log.AppendLine("NVIDIA error: " + ex.Message); }
        try { foreach (var st in NvTweaks.Read(s.GameExe)) log.AppendLine($"  {st.Tweak.Label}: {st.Current}"); }
        catch (Exception ex) { log.AppendLine("NVIDIA read error: " + ex.Message); }
        return log.ToString();
    }

    /// <summary>8 s: which events DxgKrnl (present) and the Services provider deliver here.</summary>
    private static string TraceTest()
    {
        var log = new StringBuilder();
        var counts = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        var samples = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        using var session = new Microsoft.Diagnostics.Tracing.Session.TraceEventSession("GameGuru-TraceTest") { StopOnDispose = true, BufferSizeMB = 64 };
        session.EnableProvider(new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D"), Microsoft.Diagnostics.Tracing.TraceEventLevel.Informational, 0x8000000); // DxgKrnl, Present keyword
        session.EnableProvider(new Guid("0063715B-EEDA-4007-9429-AD526F62696E"), Microsoft.Diagnostics.Tracing.TraceEventLevel.Verbose);      // Services
        session.Source.Dynamic.All += ev =>
        {
            string key = $"{ev.ProviderName}/{ev.EventName}";
            counts.AddOrUpdate(key, 1, (_, n) => n + 1);
            samples.TryAdd(key, $"pid {ev.ProcessID} fields: {string.Join(",", ev.PayloadNames)} | {string.Join(", ", ev.PayloadNames.Take(4).Select(n => n + "=" + ev.PayloadByName(n)))}");
        };
        new Thread(() => { try { session.Source.Process(); } catch (Exception) { } }) { IsBackground = true }.Start();
        Thread.Sleep(8000);
        foreach (var (k, n) in counts.OrderByDescending(x => x.Value).Take(25))
            log.AppendLine($"{n,6}  {k}\n        {samples[k]}");
        return log.ToString();
    }

    private static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (ArgumentException) { return "?"; }
    }

    /// <summary>6 s of present tracing: frames per process.</summary>
    private static string PresentTest()
    {
        using var pw = new PresentWatcher();
        Thread.Sleep(6000);
        var counts = pw.DrainCounts();
        var text = new StringBuilder($"present watcher: {pw.Status}, {pw.Events} present events\n");
        foreach (var (pid, n) in counts.OrderByDescending(x => x.Value).Take(10))
            text.AppendLine($"  {n,5} frames  {ProcessName(pid)} (pid {pid})");
        return text.ToString();
    }

    /// <summary>12 s of process-start tracing, then the same analysis the recorder uses.</summary>
    private static string WatchTest()
    {
        using var w = new ProcessStartWatcher();
        using var pw = new PresentWatcher();
        Thread.Sleep(12000);
        var frames = pw.DrainCounts();
        Thread.Sleep(2000); // let late ETW events arrive
        var starts = w.Drain(all: true);
        var text = new StringBuilder($"watcher: {w.Status}, {starts.Count} starts, raised {w.Raised}\n");
        foreach (var p in starts) text.AppendLine($"{p.when:HH:mm:ss.fff} {p.name} by {p.parent}");
        text.AppendLine(Analyzer.ToText(Recorder.ProcessStartFindings(starts, 0.2)));
        text.AppendLine($"present watcher: {pw.Status}, {pw.Events} present events");
        foreach (var (pid, n) in frames.OrderByDescending(x => x.Value).Take(6))
            text.AppendLine($"  {n,5} frames  {ProcessName(pid)} (pid {pid})");
        return text.ToString();
    }

    /// <summary>The Windows events page, headless: power/hardware events of the last 45 days.</summary>
    private static string EventsTest()
    {
        var all = SystemEvents.Read(45);
        var sb = new StringBuilder($"{all.Count} events read, {all.Count(x => x.Hardware)} power/hardware\n");
        foreach (var x in all.Where(x => x.Hardware).Take(40))
            sb.AppendLine($"{x.Time:yyyy-MM-dd HH:mm:ss} {x.Level,-8} {x.Source} {x.Id}: {x.FirstLine}\n    → {x.Hint}");
        return sb.ToString();
    }

    /// <summary>All collectors for 8 seconds.</summary>
    private static string SelfTest()
    {
        var sb = new StringBuilder();
        var settings = Settings.Load();
        using var mon = new SystemMonitor(settings);
        var done = new ManualResetEventSlim();
        int ticks = 0;
        mon.Tick += d =>
        {
            var s = d.Snap;
            sb.AppendLine($"{s.Time:HH:mm:ss} cpu {s.CpuPct:0}% core {s.CpuMaxCorePct:0}% {s.CpuClockMHz:0}MHz {s.CpuTempC:0.0}C {s.CpuPowerW:0}W " +
                          $"dpc {s.DpcPct:0.00}% isr {s.IsrPct:0.00}% | ram {s.RamUsedGB:0.0}/{s.RamTotalGB:0}GB standby {s.StandbyGB:0.0} pr/s {s.HardFaultsPerSec:0} | " +
                          $"disk r{s.DiskReadMBs:0.0} w{s.DiskWriteMBs:0.0} lat {s.DiskLatencyMs:0.00}ms nvme {s.NvmeTempC:0}C | net {s.NetDownMbit:0.0}/{s.NetUpMbit:0.0} ping {s.PingMs} jit {s.JitterMs:0.0} | " +
                          $"gpu {s.GpuPct}% {s.GpuTempC}C fan {s.GpuFanPct}% {s.GpuClockMHz}MHz {s.GpuPowerW}W vram {s.VramUsedMB}/{s.VramTotalMB} shared {s.SharedGpuMemMB:0} gen{s.PcieGen} [{s.GpuLimits}] | " +
                          $"stalls {s.Stalls} worst {s.WorstStallMs:0.0} | fans {s.Fans} | top {s.TopProcs}");
            if (++ticks >= 8) done.Set();
        };
        done.Wait(TimeSpan.FromSeconds(30));
        sb.AppendLine("sensors: " + mon.SensorStatus);
        sb.AppendLine("top cpu procs: " + string.Join(", ", mon.Processes.OrderByDescending(p => p.CpuPct).Take(6)
            .Select(p => $"{p.Name} {p.CpuPct:0.00}% disk {p.DiskMBs:0.00}MB/s")));
        sb.AppendLine();
        sb.AppendLine("LIVE ANALYSIS:");
        sb.AppendLine(Analyzer.ToText(Analyzer.Analyze(mon.History(60))));
        sb.AppendLine("CHECKS:");
        sb.AppendLine(Analyzer.ToText(SystemChecks.Run(settings, Engine.IsAdmin)));
        sb.AppendLine("admin: " + Engine.IsAdmin);
        return sb.ToString();
    }
}
