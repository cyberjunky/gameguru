namespace GameGuru.Core;

/// <summary>
/// Frame times of the game, measured with GameGuru's own ETW present tracing (PresentWatcher).
/// It does not open the game process, so it works with BF6's anti-cheat, and needs no extra tool.
/// (PresentMon 2.6.1 captured no frames at all on this Windows build.)
/// </summary>
internal sealed class FrameMonitor : IDisposable
{
    /// <summary>Always available (built in); kept for the UI.</summary>
    public static bool Installed => true;

    readonly List<double> _recent = []; // for the rolling median
    PresentWatcher? _watcher;

    public bool Running => _watcher != null;
    public string LastError { get; private set; } = "";
    public bool GaveUp { get; private set; }
    int _pid;
    /// <summary>Which processes produced frame events, and which kind the game uses (for the report).</summary>
    public string Diagnostics => _watcher == null ? "" : _watcher.Summary(_pid) + (_watcher.LastKind.Length > 0 ? $"; game frames from \"{_watcher.LastKind}\" events" : "");

    public void Start(int pid)
    {
        if (pid != _pid && pid > 0) GaveUp = false; // a new game process: try again
        if (GaveUp) return;
        if (_watcher == null)
        {
            var w = new PresentWatcher();
            if (w.Status != "ok")
            {
                LastError = w.Status;
                GaveUp = true;
                _pid = pid;
                w.Dispose();
                return;
            }
            _watcher = w;
        }
        _watcher.TargetPid = pid;
        _pid = pid;
    }

    /// <summary>Called once per second: drains frames and fills FPS/spike stats.</summary>
    public List<double> Fill(Snapshot s)
    {
        var list = _watcher?.DrainTarget() ?? [];
        if (list.Count == 0) return list;

        _recent.AddRange(list);
        if (_recent.Count > 600) _recent.RemoveRange(0, _recent.Count - 600);
        double median = Median(_recent);

        s.Frames = list.Count;
        s.AvgFrameMs = list.Average();
        s.Fps = 1000.0 / s.AvgFrameMs;
        s.MaxFrameMs = list.Max();
        s.FrameSpikes = list.Count(f => IsSpike(f, median));
        return list;
    }

    public static bool IsSpike(double frameMs, double medianMs) => frameMs > Math.Max(medianMs * 2.5, medianMs + 10);

    public static double Median(IReadOnlyList<double> v)
    {
        if (v.Count == 0) return double.NaN;
        var a = v.ToArray();
        Array.Sort(a);
        return a[a.Length / 2];
    }

    public void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        _recent.Clear();
    }

    public void Dispose() => Stop();
}
