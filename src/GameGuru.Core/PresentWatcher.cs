using System.Collections.Concurrent;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace GameGuru.Core;

/// <summary>
/// Frame times without PresentMon: a real-time ETW session on the graphics kernel (DxgKrnl). Every Present call of the game is an event carrying its process ID; the time between
/// two Present calls of the game is its frame time ("MsBetweenPresents"). Needs admin.
/// The game process is never opened, so anti-cheat protection does not matter.
/// </summary>
internal sealed class PresentWatcher : IDisposable
{
    // Microsoft-Windows-DxgKrnl, keyword "Present": logged by the graphics kernel for every
    // Present call, in the context of the calling process. A game's anti-cheat can block
    // user-mode (DXGI) trace events inside the game, but not these.
    static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    const ulong KeywordPresent = 0x8000000;
    const string SessionName = "GameGuru-Frames";

    readonly TraceEventSession? _session;
    public string Status { get; } = "";
    public volatile int TargetPid;          // 0 = all processes (diagnostics)
    public int Events;

    public PresentWatcher()
    {
        try
        {
            _session = new TraceEventSession(SessionName) { StopOnDispose = true, BufferSizeMB = 64 };
            _session.EnableProvider(DxgKrnl, TraceEventLevel.Informational, KeywordPresent);
            _session.Source.Dynamic.All += OnEvent;
            new Thread(() => { try { _session.Source.Process(); } catch { } }) { IsBackground = true, Name = "PresentTrace" }.Start();
            Status = "ok";
        }
        catch (Exception ex)
        {
            _session?.Dispose();
            _session = null;
            Status = "frame tracing unavailable: " + ex.Message;
        }
    }

    // One of these is logged per frame, depending on how the app presents:
    //   Present = windowed/borderless and most flip-model apps, Flip = exclusive fullscreen,
    //   Blit = legacy windowed copies. Each kind is timed separately; the busiest kind wins.
    static readonly string[] Kinds = ["Present", "Flip", "Blit"];
    readonly ConcurrentDictionary<(int pid, string kind), double> _last = new();
    readonly ConcurrentQueue<(int pid, string kind, double ms)> _q = new();
    readonly ConcurrentDictionary<(int pid, string kind), int> _seen = new();

    void OnEvent(TraceEvent e)
    {
        string kind = e.EventName;
        if (Array.IndexOf(Kinds, kind) < 0) return;
        Interlocked.Increment(ref Events);
        int pid = e.ProcessID;
        _seen.AddOrUpdate((pid, kind), 1, (_, n) => n + 1);
        int target = TargetPid;
        if (target != 0 && pid != target) return;
        double t = e.TimeStampRelativeMSec;
        if (_last.TryGetValue((pid, kind), out var prev))
        {
            double ms = t - prev;
            if (ms > 0 && ms < 5000) _q.Enqueue((pid, kind, ms));
        }
        _last[(pid, kind)] = t;
    }

    /// <summary>Frame times (ms) since the last call for the target process, from its busiest event kind.</summary>
    public List<double> DrainTarget()
    {
        var all = new List<(int pid, string kind, double ms)>();
        while (_q.TryDequeue(out var f)) all.Add(f);
        if (all.Count == 0) return [];
        var best = all.GroupBy(x => x.kind).OrderByDescending(g => g.Count()).First();
        LastKind = best.Key;
        return best.Select(x => x.ms).ToList();
    }

    public string LastKind { get; private set; } = "";

    /// <summary>Diagnostics: which processes produced which frame events (top 5).</summary>
    public string Summary(int gamePid) =>
        string.Join(", ", _seen.OrderByDescending(x => x.Value).Take(5)
            .Select(x => $"{(x.Key.pid == gamePid ? "GAME" : "pid " + x.Key.pid)} {x.Key.kind} {x.Value}"));
    /// <summary>Diagnostics: frames per process since the last call.</summary>
    public Dictionary<int, int> DrainCounts()
    {
        var d = new Dictionary<int, int>();
        while (_q.TryDequeue(out var f)) d[f.pid] = d.GetValueOrDefault(f.pid) + 1;
        return d;
    }

    public void Dispose()
    {
        try { _session?.Dispose(); } catch { }
    }
}
