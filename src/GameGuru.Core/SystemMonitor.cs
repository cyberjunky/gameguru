namespace GameGuru.Core;

public sealed class TickData
{
    public required Snapshot Snap { get; init; }
    public required List<(DateTime when, double ms)> Stalls { get; init; }
    public required List<double> Frames { get; init; }
}

/// <summary>Collects all metrics once per second on a background thread.</summary>
public sealed class SystemMonitor : IDisposable
{
    readonly Settings _settings;
    readonly CancellationTokenSource _cts = new();
    SystemCounters? _counters;
    HardwareSensors? _hw;
    readonly NvidiaSmi _gpu = new();
    readonly StallDetector _stalls = new();
    readonly NetProbe? _net;
    readonly NetProbe? _router;
    readonly ProcessMonitor _procs = new();
    readonly FrameMonitor _frames = new();
    readonly object _histLock = new();
    readonly List<Snapshot> _history = [];

    public event Action<TickData>? Tick;
    /// <summary>Raised every 2 s in light mode (only GamePid is updated).</summary>
    public event Action? LiteTick;
    /// <summary>Notable events for the activity log (frame capture started/failed, …).</summary>
    public event Action<string>? Notice;
    int _noticedPid;
    bool _framesNoticed;

    /// <summary>Light mode: used while the window is in the tray and nothing is being recorded.</summary>
    public volatile bool Lite;

#if DEBUG
    readonly IReadOnlyList<ProcInfo>? _demoProcesses;

    /// <summary>Made-up data for the README pictures: nothing is measured.</summary>
    public SystemMonitor(Settings settings, List<Snapshot> history, IReadOnlyList<ProcInfo> processes, int gamePid)
    {
        _settings = settings;
        _history = history;
        _demoProcesses = processes;
        GamePid = gamePid;
    }

    public IReadOnlyList<ProcInfo> Processes => _demoProcesses ?? _procs.Latest;
#else
    public IReadOnlyList<ProcInfo> Processes => _procs.Latest;
#endif
    public string SensorStatus => _hw?.Status ?? (!_settings.SensorPolling ? "off (low-impact mode)" : null) ??"startingâ€¦";
    public bool GpuAvailable => _gpu.Available;
    public bool FrameCaptureRunning => _frames.Running;
    public string FrameCaptureError => _frames.LastError;
    public string FrameDiagnostics => _frames.Diagnostics;

    /// <summary>While recording: keep the frame trace alive even before the game starts. BF6's anti-cheat
    /// refuses new graphics traces while the game runs, so the trace must already exist.</summary>
    public volatile bool KeepFrameCapture;

    public void PrepareFrameCapture()
    {
        KeepFrameCapture = true;
        if (!_frames.Running) _frames.Start(-1); // -1 = no target yet
        Notice?.Invoke(_frames.Running ? "Frame trace ready (started before the game)" : "Frame trace could not start: " + _frames.LastError);
    }
    public int? GamePid { get; private set; }

    public SystemMonitor(Settings settings)
    {
        _settings = settings;
        _net = new NetProbe(settings.PingTarget);
        if (NetProbe.DefaultGateway() is { } gw) _router = new NetProbe(gw);
        _ = Task.Run(Loop);
    }

    public List<Snapshot> History(int seconds)
    {
        lock (_histLock) return _history.Skip(Math.Max(0, _history.Count - seconds)).ToList();
    }

    public void SetPingTarget(string t) { if (_net is not null) _net.Target = t; }

    async Task Loop()
    {
        // heavy init off the UI thread
        _counters = new SystemCounters();
        // LibreHardwareMonitor probes the Super I/O / EC chips when it opens: only do that when sensors are wanted
        if (_settings.SensorPolling) _hw = new HardwareSensors();

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        int tick = 0;
        while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
        {
            tick++;
            try
            {
                if (Lite)
                {
                    // In the tray: no sensor/GPU polling, just watch for the game every 2 s.
                    if (_gpu.Running) _gpu.Stop();
                    if (_frames.Running && !KeepFrameCapture) _frames.Stop();
                    if (tick % 2 == 1)
                    {
                        var ps = System.Diagnostics.Process.GetProcessesByName(_settings.GameProcessName);
                        GamePid = ps.FirstOrDefault()?.Id;
                        foreach (var p in ps) p.Dispose();
                        LiteTick?.Invoke();
                    }
                    _stalls.Drain();
                    continue;
                }
                if (_settings.SensorPolling && !_gpu.Running) _gpu.Start();
                if (!_settings.SensorPolling && _gpu.Running) _gpu.Stop();

                var s = new Snapshot { Time = DateTime.Now };
                _counters.Fill(s);

                if (tick % 2 == 1)
                {
                    if (_settings.SensorPolling) (_hw ??= new HardwareSensors()).Update(); // switched on later
                    _procs.Update(includeGpu: _settings.SensorPolling);
                    UpdateGame();
                }
                s.SensorsOff = !_settings.SensorPolling;
                if (_settings.SensorPolling && _hw != null)
                {
                    s.CpuTempC = _hw.CpuTempC;
                    s.CpuPowerW = _hw.CpuPowerW;
                    s.NvmeTempC = _hw.NvmeTempC;
                    s.Fans = _hw.Fans;
                }

                _gpu.Fill(s);
                if (_settings.SensorPolling) s.SharedGpuMemMB = ProcessMonitor.ReadSharedAdapterMB();
                _net?.Fill(s);
                if (_router != null) (s.RouterPingMs, s.RouterLossPct) = _router.Stats();

                var procs = _procs.Latest;
                if (GamePid is int gp && procs.FirstOrDefault(p => p.Pid == gp) is { } g)
                {
                    s.GameRunning = true;
                    s.GameVramMB = _settings.SensorPolling ? g.VramMB : double.NaN;
                    s.GameSharedMB = _settings.SensorPolling ? g.SharedMB : double.NaN;
                    s.GameRamMB = g.RamMB;
                    s.GameCpuPct = g.CpuPct;
                    s.GameGpuPct = _settings.SensorPolling ? g.GpuPct : double.NaN;
                }
                s.TopProcs = string.Join(", ", procs
                    .Where(p => p.Pid != GamePid && p.Name is not ("Idle" or "System Idle Process"))
                    .OrderByDescending(p => p.CpuPct).Take(3)
                    .Where(p => p.CpuPct >= 0.5)
                    .Select(p => $"{p.Name} {p.CpuPct:0.#}%"));

                var stalls = _stalls.Drain();
                s.Stalls = stalls.Count;
                s.WorstStallMs = stalls.Count > 0 ? stalls.Max(x => x.ms) : 0;

                var frames = _frames.Running ? _frames.Fill(s) : [];
                if (frames.Count > 0 && !_framesNoticed) { _framesNoticed = true; Notice?.Invoke("Frame capture: frames arriving (" + _frames.Diagnostics + ")"); }
                if (s.GameRunning && _frames.Running && !_framesNoticed && tick % 30 == 0) Notice?.Invoke("Frame capture: no game frames yet. Seen: " + _frames.Diagnostics);

                lock (_histLock)
                {
                    _history.Add(s);
                    if (_history.Count > 1800) _history.RemoveRange(0, _history.Count - 1800);
                }
                Tick?.Invoke(new TickData { Snap = s, Stalls = stalls, Frames = frames });
            }
            catch { /* never let one bad sample kill the loop */ }
        }
    }

    void UpdateGame()
    {
        var name = _settings.GameProcessName;
        var game = _procs.Latest.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        GamePid = game?.Pid;
        if (game != null && _settings.AutoFrameCapture && FrameMonitor.Installed && (!_frames.Running || _noticedPid != game.Pid))
        {
            _frames.Start(game.Pid); // creates the trace, or points the already-running one at the game
            if (_noticedPid != game.Pid)
            {
                _noticedPid = game.Pid;
                _framesNoticed = false;
                Notice?.Invoke(_frames.Running ? $"Frame capture started for {name} (pid {game.Pid})"
                                               : $"Frame capture could not start: {_frames.LastError}");
            }
        }
        if (game == null && _frames.Running && !KeepFrameCapture)
            _frames.Stop();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _stalls.Dispose();
        _net?.Dispose();
        _router?.Dispose();
        _frames.Dispose();
        _gpu.Dispose();
        _hw?.Dispose();
        _counters?.Dispose();
    }
}

