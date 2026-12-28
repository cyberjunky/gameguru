using System.Text;

namespace GameGuru.Core;

public enum Severity { Good = 0, Info = 1, Warn = 2, Bad = 3 }

public sealed record Finding(Severity Severity, string Title, string Detail);

/// <summary>Turns raw samples into plain-language findings.</summary>
public static class Analyzer
{
    /// <param name="snaps">1-second samples.</param>
    /// <param name="stallTimes">Exact times of system stalls (optional; else taken from samples).</param>
    /// <param name="frameSpikeTimes">Exact times of frame-time spikes (optional; else taken from samples).</param>
    public static List<Finding> Analyze(IReadOnlyList<Snapshot> snaps,
        IReadOnlyList<DateTime>? stallTimes = null, IReadOnlyList<DateTime>? frameSpikeTimes = null)
    {
        var f = new List<Finding>();
        if (snaps.Count < 5) return f;
        double minutes = Math.Max(snaps.Count / 60.0, 1 / 60.0);
        var game = snaps.Where(s => s.GameRunning).ToList();
        var load = game.Count > 0 ? game : snaps;

        // The first 90 s after the game starts is loading (disk reads, shader compile,
        // anti-cheat start-up). Hiccups there are expected, so they are judged separately.
        var gameStart = game.Count > 0 ? game[0].Time : (DateTime?)null;
        bool Loading(DateTime t) => gameStart is { } gs && t >= gs.AddSeconds(-10) && t < gs.AddSeconds(90);
        var steady = snaps.Where(s => !Loading(s.Time)).ToList();
        var steadyGame = game.Where(s => !Loading(s.Time)).ToList();

        // ---- VRAM overflow -----------------------------------------------------------------
        // ~0.3-0.8 GB "shared" GPU memory is normal for DirectX 12 games; it only means
        // overflow when dedicated VRAM is (nearly) full at the same time.
        var vramPct = load.Where(s => s.VramTotalMB > 0).Select(s => s.VramUsedMB / s.VramTotalMB * 100).ToList();
        double maxShared = game.Select(s => s.GameSharedMB).Where(Ok).DefaultIfEmpty(0).Max();
        double maxGameVram = game.Select(s => s.GameVramMB).Where(Ok).DefaultIfEmpty(0).Max();
        double vramMax = vramPct.DefaultIfEmpty(0).Max();
        if (vramMax > 96 && maxShared > 1000)
            f.Add(new(Severity.Bad, "VRAM is full: textures spill into system RAM",
                $"GPU memory peaked at {vramMax:0}% (game {maxGameVram / 1024:0.0} GB, spilled {maxShared / 1024:0.0} GB to RAM). " +
                "This gives exactly the 'fine at first, stutters after a while/next round' pattern. " +
                "Lower Texture Quality one step, turn off path/ray-traced extras, and close GPU-using apps (browsers, Discord, Wallpaper Engine, overlays)."));
        else if (vramMax > 92)
            f.Add(new(Severity.Warn, "VRAM almost full",
                $"GPU memory peaked at {vramMax:0}% (game {maxGameVram / 1024:0.0} GB). One more map load can push it over: consider Texture Quality one step lower."));
        else if (game.Count > 10 && vramMax > 0)
            f.Add(new(Severity.Good, $"VRAM OK: peak {vramMax:0}%", $"Game used up to {maxGameVram / 1024:0.0} GB; no overflow into system RAM."));

        // ---- System stalls (whole PC freezes) --------------------------------------------
        var allStallTimes = stallTimes ?? snaps.Where(s => s.Stalls > 0).Select(s => s.Time).ToList();
        int loadingStalls = snaps.Where(s => Loading(s.Time)).Sum(s => s.Stalls);
        if (loadingStalls > 0 && gameStart != null)
            f.Add(new(Severity.Info, $"{loadingStalls} short freeze(s) while the game was starting",
                "Normal during loading (files, shaders, anti-cheat). Only freezes during play count below."));
        int stalls = steady.Sum(s => s.Stalls);
        double worst = steady.Select(s => s.WorstStallMs).DefaultIfEmpty(0).Max();
        minutes = Math.Max(steady.Count / 60.0, 1 / 60.0);
        var sTimes = allStallTimes.Where(t => !Loading(t)).ToList();
        double? sPeriod = Period(sTimes);
        if (stalls / minutes > 3 || worst > 50)
        {
            string per = sPeriod is double p ? $" They repeat every ~{p:0.0} s, a typical sign of software or a driver polling hardware (RGB/peripheral tools, monitoring tools, vendor services)." : "";
            f.Add(new(stalls / minutes > 10 || worst > 100 ? Severity.Bad : Severity.Warn,
                $"Whole-system stalls: {stalls} in {minutes:0.#} min (worst {worst:0} ms)",
                "The PC itself froze, not just the game." + per +
                " Apply Gaming mode (closes Razer/SteelSeries/Lenovo/monitoring tools), update chipset + NVIDIA drivers, and check DPC% below."));
        }

        // ---- DPC / ISR -------------------------------------------------------------------
        double dpcMax = snaps.Max(s => s.DpcPct), isrMax = snaps.Max(s => s.IsrPct);
        if (dpcMax > 5 || isrMax > 3)
            f.Add(new(Severity.Warn, $"High driver load: DPC peak {dpcMax:0.0}%, ISR peak {isrMax:0.0}%",
                "Drivers are stealing CPU time in bursts (often network/Wi-Fi, audio, USB or storage drivers). Update NIC/audio/chipset drivers; disable unused devices; try another USB port for mouse/headset."));

        // ---- Frame-time spikes -----------------------------------------------------------
        var withFrames = snaps.Where(s => s.Frames > 0).ToList();
        if (withFrames.Count > 5)
        {
            int spikes = withFrames.Sum(s => s.FrameSpikes);
            double fMin = withFrames.Count / 60.0;
            var fTimes = frameSpikeTimes ?? withFrames.Where(s => s.FrameSpikes > 0).Select(s => s.Time).ToList();
            double? fPeriod = Period(fTimes);
            double avgFps = withFrames.Sum(s => s.Frames) / withFrames.Sum(s => s.Frames * s.AvgFrameMs / 1000.0);
            if (spikes / fMin > 5)
                f.Add(new(spikes / fMin > 20 ? Severity.Bad : Severity.Warn,
                    $"Frame-time spikes: {spikes} in {fMin:0.#} min (avg {avgFps:0} fps)",
                    (fPeriod is double fp ? $"Spikes repeat every ~{fp:0.0} s, so something periodic is interrupting the game. " : "") +
                    "See 'Busy during spikes' below for the most likely cause."));
            else
                f.Add(new(Severity.Good, $"Frame pacing OK (avg {avgFps:0} fps)", $"{spikes} spikes in {fMin:0.#} min."));
        }

        // ---- Regular hitches seen as GPU load drops -------------------------------------
        // Without frame times this is the best hitch signal: the game stops feeding the GPU for a moment.
        var gpuSeries = steadyGame.Select(s => (s.Time, v: Ok(s.GpuPct) ? s.GpuPct : s.GameGpuPct)).Where(x => Ok(x.v)).ToList();
        if (gpuSeries.Count > 40)
        {
            double med = FrameMonitor.Median(gpuSeries.Select(x => x.v).ToList());
            if (med >= 5)
            {
                // a dip = clearly below the typical load; consecutive dip seconds count as one hitch
                var dipStarts = new List<DateTime>();
                DateTime last = DateTime.MinValue;
                foreach (var (t, v) in gpuSeries)
                {
                    if (v < med * 0.7)
                    {
                        if ((t - last).TotalSeconds > 1.5) dipStarts.Add(t);
                        last = t;
                    }
                }
                double? per = Period(dipStarts);
                if (per is double p && dipStarts.Count >= 6)
                    f.Add(new(Severity.Bad, $"Regular game hitch about every {p:0} s ({dipStarts.Count}x)",
                        $"GPU load drops from ~{med:0}% to below {med * 0.7:0}% on a fixed rhythm, so the game stalls regularly while the PC itself does not freeze. " +
                        "The GPU sample rate is 2 s, so the real interval can be shorter (e.g. 1.5 or 3 s); the frame times give the exact rhythm. " +
                        "Typical causes of such a fixed rhythm: hardware monitoring that polls the CPU's SMU or the NVIDIA driver (HWiNFO, Afterburner, iCUE/Razer/SteelSeries, and GameGuru's own sensors: compare with a low-impact recording), " +
                        "a USB device that disconnects/reconnects, or the game streaming data."));
            }
        }

        // ---- Thermals / limits -----------------------------------------------------------
        double cpuT = load.Select(s => s.CpuTempC).Where(Ok).DefaultIfEmpty(double.NaN).Max();
        if (cpuT > 90) f.Add(new(Severity.Bad, $"CPU too hot: {cpuT:0} °C", "Check the CPU cooler/fans and dust. Hot CPUs clock down mid-match."));
        double gpuT = load.Select(s => s.GpuTempC).Where(Ok).DefaultIfEmpty(double.NaN).Max();
        var thermal = load.Count(s => s.GpuLimits.Contains("thermal") || s.GpuLimits.Contains("HW slowdown") || s.GpuLimits.Contains("brake"));
        if (thermal > 0 || gpuT > 85)
            f.Add(new(Severity.Bad, $"GPU thermal/hardware slowdown ({thermal}s, max {gpuT:0} °C)",
                "The graphics card cut its clocks because of heat or the power connector. Check case airflow and that the 12V-2x6 power cable is fully seated."));

        // ---- CPU clocks while gaming -----------------------------------------------------
        var perf = game.Select(s => s.CpuPerfPct).Where(Ok).ToList();
        if (perf.Count > 10 && perf.Average() < 85)
            f.Add(new(Severity.Warn, $"CPU runs at {perf.Average():0}% of base clock while gaming",
                "The CPU is clocking down. Apply Gaming mode (Ultimate Performance plan, min CPU state 100%)."));

        // ---- PCIe link -------------------------------------------------------------------
        var busy = load.Where(s => s.GpuPct > 60 && s.PcieGen > 0).ToList();
        if (busy.Count > 5 && busy.Max(s => s.PcieGen) < 4)
            f.Add(new(Severity.Bad, $"GPU link only PCIe Gen{busy.Max(s => s.PcieGen)} under load",
                "Expected Gen4 on this board. Check the BIOS slot setting (Auto/Gen4), reseat the card, avoid risers."));

        // ---- Memory / paging -------------------------------------------------------------
        double minAvail = snaps.Min(s => s.RamTotalGB - s.RamUsedGB);
        if (minAvail < 4) f.Add(new(Severity.Bad, $"Low free RAM: {minAvail:0.0} GB", "Close memory-heavy apps."));
        // Reading game files is normal while loading; only sustained reads during play matter.
        int pagingSecs = steadyGame.Count(s => s.HardFaultsPerSec > 1000);
        if (steadyGame.Count > 30 && pagingSecs > steadyGame.Count * 0.1)
            f.Add(new(Severity.Warn, $"Heavy disk reads during play ({pagingSecs} s with >1000 page reads/s)",
                "The game keeps loading data while you play (texture streaming or shader cache). Make sure the game is on the NVMe and the NVIDIA shader cache size is unlimited."));

        // ---- Cold start: Defender scanning the game while it loads ----------------------
        if (gameStart != null && snaps.Where(s => Loading(s.Time)).Any(s => s.TopProcs.Contains("MsMpEng")))
            f.Add(new(Severity.Info, "Microsoft Defender scanned the game while it loaded",
                "Makes the first start after a reboot slower. Enable 'Defender: skip scanning the game + shader cache folders' in Gaming mode to avoid it (Defender itself stays on)."));

        // ---- Disk latency ----------------------------------------------------------------
        double lat = snaps.Max(s => s.DiskLatencyMs);
        if (lat > 50) f.Add(new(Severity.Bad, $"Disk latency spikes up to {lat:0} ms", "Something hammers the disk (Windows Update, Defender scan, indexing, cloud sync). Gaming mode pauses most of these."));
        else if (lat > 20) f.Add(new(Severity.Warn, $"Disk latency up to {lat:0} ms", "Usually fine for NVMe below 10 ms."));

        // ---- Network ---------------------------------------------------------------------
        double loss = snaps.Max(s => s.LossPct);
        double jit = snaps.Select(s => s.JitterMs).Where(Ok).DefaultIfEmpty(0).Max();
        double pingMax = snaps.Select(s => s.PingMs).Where(Ok).DefaultIfEmpty(0).Max();
        double rLoss = snaps.Max(s => s.RouterLossPct);
        double rPing = snaps.Select(s => s.RouterPingMs).Where(Ok).DefaultIfEmpty(0).Max();
        double nicErr = snaps.Sum(s => s.NicErrors);
        double retrans = snaps.Select(s => s.TcpRetransPerSec).Where(Ok).DefaultIfEmpty(0).Max();
        bool haveRouter = snaps.Any(s => Ok(s.RouterPingMs));
        if (nicErr > 0)
            f.Add(new(Severity.Bad, $"Network card errors: {nicErr:0} bad or dropped packets",
                "Points to the cable, the switch/router port or the network driver. Try another cable/port and update the network driver."));
        if (rLoss > 1 || rPing > 20)
            f.Add(new(Severity.Warn, $"Local network unstable: router ping up to {rPing:0} ms, loss {rLoss:0.#}%",
                "The problem is between this PC and your router (cable, Wi-Fi, switch, router busy). Use a cable straight to the router; restart the router."));
        else if (loss > 1 || jit > 15 || pingMax > 150)
            f.Add(new(Severity.Warn, $"Internet unstable: loss {loss:0.#}%, jitter up to {jit:0} ms, ping peak {pingMax:0} ms",
                (haveRouter ? "Your local network is fine (router ping OK), so it is the internet connection or provider. " : "") +
                "Gives rubber-banding rather than frame stutter. Pause downloads/cloud sync on all devices, enable router QoS for this PC."));
        else if (Ok(pingMax) && pingMax > 0)
            f.Add(new(Severity.Good, $"Network OK: ping {pingMax:0} ms peak, {loss:0}% loss{(haveRouter ? $", router {(rPing < 1 ? "<1" : rPing.ToString("0"))} ms" : "")}",
                "No packet loss or jitter: the network is not the cause of stutter. (BF6 talks to its game server, which may be further away than this test.)"));
        if (retrans > 20)
            f.Add(new(Severity.Info, $"TCP retransmissions up to {retrans:0}/s",
                "Some connections had to resend data. Usually a busy upload (cloud backup, streaming) or a bad link."));

        // ---- Bottleneck ------------------------------------------------------------------
        var heavy = steadyGame.Where(s => Ok(s.GpuPct)).ToList();
        if (heavy.Count > 20)
        {
            double gpuAvg = heavy.Average(s => s.GpuPct), gameCpu = heavy.Select(s => s.GameCpuPct).Where(Ok).DefaultIfEmpty(0).Average();
            if (gpuAvg < 65)
                f.Add(new(Severity.Warn, $"Graphics card only {gpuAvg:0}% busy while playing",
                    $"The graphics card waits for something else: the CPU (the game used {gameCpu:0}% of all CPU threads), or a frame cap (menu, V-Sync, in-game FPS limit, Reflex). " +
                    "The frame times tell which. If it is the CPU: lower CPU-heavy settings (terrain, effects, destruction, high player counts) and keep gaming mode on."));
        }

        // ---- Correlation: what was going on during spikes ----------------------------------
        var spikeSecs = new HashSet<DateTime>(snaps.Where(s => s.Stalls > 0 || s.FrameSpikes > 0).Select(s => Sec(s.Time)));
        if (spikeSecs.Count >= 3)
        {
            var during = snaps.Where(s => spikeSecs.Contains(Sec(s.Time))).ToList();
            var calm = snaps.Where(s => !spikeSecs.Contains(Sec(s.Time))).ToList();
            if (calm.Count >= 5)
            {
                var hints = new List<string>();
                Compare("disk latency", s => s.DiskLatencyMs, 2);
                Compare("page reads", s => s.HardFaultsPerSec, 20);
                Compare("DPC time", s => s.DpcPct, 0.5);
                Compare("ping", s => s.PingMs, 10);
                Compare("busiest CPU core", s => s.CpuMaxCorePct, 15);

                var procCount = during.SelectMany(s => s.TopProcs.Split(", ", StringSplitOptions.RemoveEmptyEntries))
                    .Select(p => p[..Math.Max(0, p.LastIndexOf(' '))]).Where(n => n.Length > 0)
                    .GroupBy(n => n).OrderByDescending(g => g.Count()).Take(4)
                    .Select(g => $"{g.Key} ({g.Count()}x)");
                string procs = string.Join(", ", procCount);
                f.Add(new(Severity.Info, "Busy during spikes",
                    (hints.Count > 0 ? "Elevated: " + string.Join("; ", hints) + ". " : "No single metric stood out. ") +
                    (procs.Length > 0 ? "Most active processes: " + procs + "." : "")));

                void Compare(string name, Func<Snapshot, double> sel, double minDelta)
                {
                    var a = during.Select(sel).Where(Ok).ToList();
                    var b = calm.Select(sel).Where(Ok).ToList();
                    if (a.Count == 0 || b.Count == 0) return;
                    double da = a.Average(), db = b.Average();
                    if (da > db * 1.5 && da - db > minDelta) hints.Add($"{name} {da:0.#} vs {db:0.#} normally");
                }
            }
        }

        // ---- Trend: getting worse over time? (first vs. later rounds) ------------------------
        if (game.Count > 600)
        {
            var first = game.Take(180).ToList();
            var last = game.Skip(game.Count - 180).ToList();
            var trend = new List<string>();
            Trend("game VRAM", s => s.GameVramMB / 1024, "GB", 0.5);
            Trend("spilled to RAM", s => s.GameSharedMB / 1024, "GB", 0.3);
            Trend("game RAM", s => s.GameRamMB / 1024, "GB", 1.5);
            Trend("GPU temp", s => s.GpuTempC, "°C", 8);
            Trend("CPU temp", s => s.CpuTempC, "°C", 8);
            Trend("frame spikes/min", s => s.FrameSpikes * 60.0, "", 5);
            if (trend.Count > 0)
                f.Add(new(Severity.Warn, "Gets worse over time", "First 3 min vs last 3 min: " + string.Join("; ", trend) +
                    ". Growing memory = leak/overflow; restarting the game between sessions clears it."));

            void Trend(string name, Func<Snapshot, double> sel, string unit, double minDelta)
            {
                var a = first.Select(sel).Where(Ok).ToList();
                var b = last.Select(sel).Where(Ok).ToList();
                if (a.Count == 0 || b.Count == 0) return;
                double da = a.Average(), db = b.Average();
                if (db - da > minDelta) trend.Add($"{name} {da:0.#} → {db:0.#} {unit}");
            }
        }

        if (f.All(x => x.Severity <= Severity.Info))
            f.Insert(0, new(Severity.Good, "No problems detected", "Nothing out of the ordinary in this period."));
        return f.OrderByDescending(x => x.Severity).ToList();
    }

    static DateTime Sec(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second);
    static bool Ok(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    /// <summary>Returns the repeat interval in seconds if events are clearly periodic.</summary>
    public static double? Period(IReadOnlyList<DateTime> times)
    {
        if (times.Count < 6) return null;
        var gaps = new List<double>();
        for (int i = 1; i < times.Count; i++)
        {
            double g = (times[i] - times[i - 1]).TotalSeconds;
            if (g > 0.3) gaps.Add(g); // ignore bursts within one hitch
        }
        if (gaps.Count < 5) return null;
        double m = FrameMonitor.Median(gaps);
        if (m < 0.5 || m > 30) return null;
        // count gaps that are ~ m or ~ a multiple of m (missed beats)
        int hits = gaps.Count(g => { double r = g / m; return Math.Abs(r - Math.Round(r)) < 0.2 && Math.Round(r) >= 1; });
        return hits >= gaps.Count * 0.6 ? m : null;
    }

    public static string ToText(IEnumerable<Finding> findings)
    {
        var sb = new StringBuilder();
        foreach (var x in findings)
        {
            string tag = x.Severity switch { Severity.Bad => "[!!]", Severity.Warn => "[! ]", Severity.Good => "[ok]", _ => "[i ]" };
            sb.AppendLine($"{tag} {x.Title}");
            sb.AppendLine("     " + x.Detail);
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
