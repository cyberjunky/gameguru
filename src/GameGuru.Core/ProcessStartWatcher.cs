using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace GameGuru.Core;

/// <summary>
/// Logs every process that starts (needs admin, very low overhead).
/// Preferred: the Windows kernel trace, which includes the image name and full command line,
/// so even a svchost that lives for a fraction of a second is named after its service.
/// Fallback (if another tool owns the kernel trace): the Microsoft-Windows-Kernel-Process provider.
/// Programs that keep relaunching on a timer — a helper stuck in a sign-in loop, an updater,
/// a service Windows keeps restarting — cause regular hitches (process start + Defender scan).
/// </summary>
internal sealed class ProcessStartWatcher : IDisposable
{
    const string FallbackSessionName = "GameGuru-ProcessStarts";
    const ulong KeywordProcess = 0x10; // WINEVENT_KEYWORD_PROCESS (start + stop)

    sealed class Pending { public DateTime When; public int Pid; public int ParentPid; }

    readonly TraceEventSession? _session;
    readonly object _lock = new();
    readonly List<Pending> _pending = [];
    readonly Dictionary<int, string> _names = [];   // pid -> name
    public string Status { get; } = "";
    public int Raised;

    public ProcessStartWatcher()
    {
        // 1) kernel trace with command lines
        try
        {
            var s = new TraceEventSession(KernelTraceEventParser.KernelSessionName) { StopOnDispose = true };
            s.EnableKernelProvider(KernelTraceEventParser.Keywords.Process);
            s.Source.Kernel.ProcessStart += d =>
            {
                Interlocked.Increment(ref Raised);
                string name = Path.GetFileNameWithoutExtension(d.ImageFileName ?? "?");
                if (name.Equals("svchost", StringComparison.OrdinalIgnoreCase) && ServiceIn(d.CommandLine) is { } svc)
                    name = $"svchost ({svc})";
                Add(d.TimeStamp, d.ProcessID, d.ParentID, name);
            };
            new Thread(() => { try { s.Source.Process(); } catch { } }) { IsBackground = true, Name = "ProcessStartTrace" }.Start();
            _session = s;
            Status = "ok";
            return;
        }
        catch { /* kernel logger busy or unavailable: fall back */ }

        // 2) Kernel-Process provider (no command line; names looked up per PID)
        try
        {
            _session = new TraceEventSession(FallbackSessionName) { StopOnDispose = true };
            _session.EnableProvider("Microsoft-Windows-Kernel-Process", TraceEventLevel.Informational, KeywordProcess);
            _session.Source.Dynamic.All += OnFallbackEvent;
            new Thread(() => { try { _session.Source.Process(); } catch { } }) { IsBackground = true, Name = "ProcessStartTrace" }.Start();
            Status = "ok (without command lines)";
        }
        catch (Exception ex)
        {
            _session?.Dispose();
            _session = null;
            Status = "process start tracing unavailable: " + ex.Message;
        }
    }

    void Add(DateTime when, int pid, int ppid, string? name)
    {
        lock (_lock)
        {
            if (name != null) _names[pid] = name;
            _pending.Add(new Pending { When = when, Pid = pid, ParentPid = ppid });
        }
    }

    void OnFallbackEvent(TraceEvent e)
    {
        try
        {
            if (e.EventName.StartsWith("ProcessStart", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Raised);
                Add(e.TimeStamp, Convert.ToInt32(e.PayloadByName("ProcessID")), Convert.ToInt32(e.PayloadByName("ParentProcessID")),
                    TryName(Convert.ToInt32(e.PayloadByName("ProcessID"))));
            }
            else if (e.EventName.StartsWith("ProcessStop", StringComparison.Ordinal) && e.PayloadNames.Contains("ImageName"))
            {
                int pid = Convert.ToInt32(e.PayloadByName("ProcessID"));
                string image = e.PayloadByName("ImageName")?.ToString() ?? "";
                if (image.Length > 0)
                    lock (_lock) _names.TryAdd(pid, Path.GetFileNameWithoutExtension(image));
            }
        }
        catch { }
    }

    /// <summary>The service in a svchost command line: "-s Name" (own process) or "-k Group".</summary>
    static string? ServiceIn(string? cmd)
    {
        if (string.IsNullOrEmpty(cmd)) return null;
        var m = Regex.Match(cmd, @"\s-s\s+(\S+)");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(cmd, @"\s-k\s+(\S+)");
        return m.Success ? "group " + m.Groups[1].Value : null;
    }

    static string? TryName(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName; }
        catch { return null; }
    }

    string Resolve(int pid)
    {
        if (_names.TryGetValue(pid, out var n)) return n;
        var live = TryName(pid);
        if (live != null) { _names[pid] = live; return live; }
        return "pid " + pid;
    }

    /// <summary>Returns starts whose name is known, or that are older than 5 s (named "pid N" then).</summary>
    public List<(DateTime when, string name, int pid, string parent)> Drain(bool all = false)
    {
        var list = new List<(DateTime, string, int, string)>();
        lock (_lock)
        {
            var now = DateTime.Now;
            for (int i = 0; i < _pending.Count; i++)
            {
                var p = _pending[i];
                bool known = _names.ContainsKey(p.Pid) || TryName(p.Pid) != null;
                if (!known && !all && (now - p.When).TotalSeconds < 5) continue;
                list.Add((p.When, Resolve(p.Pid), p.Pid, Resolve(p.ParentPid)));
                _pending.RemoveAt(i--);
            }
        }
        return list;
    }

    public void Dispose()
    {
        try { _session?.Dispose(); } catch { }
    }
}
