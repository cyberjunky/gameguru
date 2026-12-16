using System.Diagnostics;

namespace GameGuru.Core;

public sealed class ProcInfo
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public double CpuPct { get; set; }
    public double RamMB { get; set; }
    public double DiskMBs { get; set; }
    public double GpuPct { get; set; }
    public double VramMB { get; set; }
    public double SharedMB { get; set; }
}

/// <summary>Per-process CPU, RAM, disk I/O, GPU engine load and GPU memory (dedicated + shared).</summary>
internal sealed class ProcessMonitor
{
    readonly Dictionary<int, (long cpu100ns, ulong io, DateTime t)> _prev = [];
    Dictionary<string, CounterSample> _prevGpu = [];
    readonly int _cpuCount = Environment.ProcessorCount;

    public IReadOnlyList<ProcInfo> Latest { get; private set; } = [];

    /// <param name="includeGpu">Read the Windows GPU counters. These wake GraphicsPerfSvc and make the graphics
    /// kernel collect statistics for every process, which can make games hitch: off in low-impact mode.</param>
    public void Update(bool includeGpu = true)
    {
        var now = DateTime.UtcNow;
        var gpu = includeGpu ? ReadGpuEngine() : [];
        var (ded, shared) = includeGpu ? ReadGpuMemory() : ([], []);
        var list = new List<ProcInfo>();
        var seen = new HashSet<int>();

        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == 0) continue;
                var info = new ProcInfo { Pid = p.Id, Name = p.ProcessName };
                try { info.RamMB = p.WorkingSet64 / 1048576.0; } catch { }

                var h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        long cpu = 0; ulong io = 0;
                        if (Native.GetProcessTimes(h, out _, out _, out var k, out var u)) cpu = k + u;
                        if (Native.GetProcessIoCounters(h, out var c)) io = c.ReadTransferCount + c.WriteTransferCount;
                        if (_prev.TryGetValue(p.Id, out var pv))
                        {
                            double secs = (now - pv.t).TotalSeconds;
                            if (secs > 0)
                            {
                                info.CpuPct = Math.Max(0, (cpu - pv.cpu100ns) / (secs * 10_000_000.0) / _cpuCount * 100.0);
                                info.DiskMBs = io >= pv.io ? (io - pv.io) / secs / 1048576.0 : 0;
                            }
                        }
                        _prev[p.Id] = (cpu, io, now);
                    }
                    finally { Native.CloseHandle(h); }
                }
                seen.Add(p.Id);
                info.GpuPct = gpu.GetValueOrDefault(p.Id);
                info.VramMB = ded.GetValueOrDefault(p.Id) / 1048576.0;
                info.SharedMB = shared.GetValueOrDefault(p.Id) / 1048576.0;
                list.Add(info);
            }
        }
        foreach (var pid in _prev.Keys.Where(k => !seen.Contains(k)).ToList()) _prev.Remove(pid);
        Latest = list;
    }

    static int PidOf(string instance)
    {
        // "pid_1234_luid_0x..._phys_0_eng_0_engtype_3D"
        if (!instance.StartsWith("pid_")) return -1;
        int end = instance.IndexOf('_', 4);
        return end > 4 && int.TryParse(instance.AsSpan(4, end - 4), out var pid) ? pid : -1;
    }

    /// <summary>GPU % per process like Task Manager: busiest engine type (3D, copy, video...) per process.</summary>
    Dictionary<int, double> ReadGpuEngine()
    {
        var result = new Dictionary<int, double>();
        try
        {
            var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
            var util = data["utilization percentage"];
            if (util == null) return result;
            var current = new Dictionary<string, CounterSample>();
            var perType = new Dictionary<(int pid, string type), double>();
            foreach (InstanceData d in util.Values)
            {
                current[d.InstanceName] = d.Sample;
                if (!_prevGpu.TryGetValue(d.InstanceName, out var old)) continue;
                double v = CounterSample.Calculate(old, d.Sample);
                if (v <= 0) continue;
                int pid = PidOf(d.InstanceName);
                if (pid < 0) continue;
                int ti = d.InstanceName.LastIndexOf("engtype_", StringComparison.Ordinal);
                string type = ti >= 0 ? d.InstanceName[(ti + 8)..] : "?";
                perType[(pid, type)] = perType.GetValueOrDefault((pid, type)) + v;
            }
            _prevGpu = current;
            foreach (var ((pid, _), v) in perType)
                result[pid] = Math.Min(100, Math.Max(result.GetValueOrDefault(pid), v));
        }
        catch { }
        return result;
    }

    static (Dictionary<int, double> ded, Dictionary<int, double> shared) ReadGpuMemory()
    {
        var ded = new Dictionary<int, double>();
        var sh = new Dictionary<int, double>();
        try
        {
            var data = new PerformanceCounterCategory("GPU Process Memory").ReadCategory();
            Sum(data["dedicated usage"], ded);
            Sum(data["shared usage"], sh);
        }
        catch { }
        return (ded, sh);

        static void Sum(InstanceDataCollection? c, Dictionary<int, double> into)
        {
            if (c == null) return;
            foreach (InstanceData d in c.Values)
            {
                int pid = PidOf(d.InstanceName);
                if (pid >= 0) into[pid] = into.GetValueOrDefault(pid) + d.RawValue;
            }
        }
    }

    /// <summary>Dedicated VRAM in use on the busiest adapter, in MB (Windows counters, no NVIDIA polling).</summary>
    public static double ReadDedicatedAdapterMB()
    {
        try
        {
            var data = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
            var d = data["dedicated usage"];
            if (d == null) return double.NaN;
            double max = 0;
            foreach (InstanceData x in d.Values) max = Math.Max(max, x.RawValue);
            return max / 1048576.0;
        }
        catch { return double.NaN; }
    }

    static double? _vramTotal;

    /// <summary>Total VRAM of the largest display adapter from the driver's registry info, in MB.</summary>
    public static double VramTotalMB()
    {
        if (_vramTotal is { } v) return v;
        double best = double.NaN;
        try
        {
            using var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in cls?.GetSubKeyNames() ?? [])
            {
                if (!int.TryParse(sub, out _)) continue;
                using var k = cls!.OpenSubKey(sub);
                if (k?.GetValue("HardwareInformation.qwMemorySize") is long bytes && bytes > 0)
                    best = double.IsNaN(best) ? bytes / 1048576.0 : Math.Max(best, bytes / 1048576.0);
            }
        }
        catch { }
        _vramTotal = best;
        return best;
    }

    /// <summary>System RAM the GPU is borrowing (all adapters), in MB. High while gaming = VRAM overflow.</summary>
    public static double ReadSharedAdapterMB()
    {
        try
        {
            var data = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
            var sh = data["shared usage"];
            if (sh == null) return double.NaN;
            double max = 0;
            foreach (InstanceData d in sh.Values) max = Math.Max(max, d.RawValue);
            return max / 1048576.0;
        }
        catch { return double.NaN; }
    }
}
