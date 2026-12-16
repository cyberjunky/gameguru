using System.Diagnostics;
using System.Management;

namespace GameGuru.Core;

/// <summary>Windows performance counters for CPU, DPC/ISR, memory, disk and network.</summary>
internal sealed class SystemCounters : IDisposable
{
    readonly List<PerformanceCounter> _all = [];
    readonly PerformanceCounter? _cpu, _perf, _dpc, _isr, _dpcRate, _isrRate;
    readonly PerformanceCounter? _avail, _standbyN, _standbyR, _standbyC, _modified, _commit, _pagesIn;
    readonly PerformanceCounter? _dRead, _dWrite, _dLat, _dQueue;
    readonly List<PerformanceCounter> _cores = [];
    readonly List<(PerformanceCounter rx, PerformanceCounter tx)> _nics = [];
    readonly List<PerformanceCounter> _nicErrors = [];
    readonly PerformanceCounter? _tcpRetrans;
    double _lastNicErrors = double.NaN;

    public double TotalRamGB { get; }
    public double BaseClockMHz { get; }

    public SystemCounters()
    {
        _cpu = Make("Processor Information", "% Processor Time", "_Total");
        _perf = Make("Processor Information", "% Processor Performance", "_Total");
        _dpc = Make("Processor", "% DPC Time", "_Total");
        _isr = Make("Processor", "% Interrupt Time", "_Total");
        _dpcRate = Make("Processor", "DPCs Queued/sec", "_Total");
        _isrRate = Make("Processor", "Interrupts/sec", "_Total");

        _avail = Make("Memory", "Available MBytes");
        _standbyN = Make("Memory", "Standby Cache Normal Priority Bytes");
        _standbyR = Make("Memory", "Standby Cache Reserve Bytes");
        _standbyC = Make("Memory", "Standby Cache Core Bytes");
        _modified = Make("Memory", "Modified Page List Bytes");
        _commit = Make("Memory", "% Committed Bytes In Use");
        _pagesIn = Make("Memory", "Page Reads/sec");

        _dRead = Make("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
        _dWrite = Make("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
        _dLat = Make("PhysicalDisk", "Avg. Disk sec/Transfer", "_Total");
        _dQueue = Make("PhysicalDisk", "Current Disk Queue Length", "_Total");
        _tcpRetrans = Make("TCPv4", "Segments Retransmitted/sec");

        try
        {
            foreach (var inst in new PerformanceCounterCategory("Processor Information").GetInstanceNames())
                if (!inst.Contains("_Total") && Make("Processor Information", "% Processor Time", inst) is { } c)
                    _cores.Add(c);
        }
        catch { }

        try
        {
            foreach (var inst in new PerformanceCounterCategory("Network Interface").GetInstanceNames())
            {
                var rx = Make("Network Interface", "Bytes Received/sec", inst);
                var tx = Make("Network Interface", "Bytes Sent/sec", inst);
                if (rx != null && tx != null) _nics.Add((rx, tx));
                foreach (var n in new[] { "Packets Received Errors", "Packets Received Discarded", "Packets Outbound Errors", "Packets Outbound Discarded" })
                    if (Make("Network Interface", n, inst) is { } e) _nicErrors.Add(e);
            }
        }
        catch { }

        try
        {
            using var s = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (var o in s.Get()) TotalRamGB = Convert.ToDouble(o["TotalPhysicalMemory"]) / 1073741824.0;
            using var p = new ManagementObjectSearcher("SELECT MaxClockSpeed FROM Win32_Processor");
            foreach (var o in p.Get()) { BaseClockMHz = Convert.ToDouble(o["MaxClockSpeed"]); break; }
        }
        catch { }
    }

    PerformanceCounter? Make(string cat, string name, string inst = "")
    {
        try
        {
            var c = new PerformanceCounter(cat, name, inst, readOnly: true);
            c.NextValue(); // prime: rate counters need two samples
            _all.Add(c);
            return c;
        }
        catch { return null; }
    }

    static double V(PerformanceCounter? c)
    {
        if (c == null) return double.NaN;
        try { return c.NextValue(); } catch { return double.NaN; }
    }

    public void Fill(Snapshot s)
    {
        s.CpuPct = V(_cpu);
        double max = 0;
        foreach (var c in _cores) max = Math.Max(max, V(c));
        s.CpuMaxCorePct = Math.Min(100, max);
        s.CpuPerfPct = V(_perf);
        s.CpuClockMHz = BaseClockMHz > 0 && !double.IsNaN(s.CpuPerfPct) ? BaseClockMHz * s.CpuPerfPct / 100.0 : double.NaN;
        s.DpcPct = V(_dpc);
        s.IsrPct = V(_isr);
        s.DpcPerSec = V(_dpcRate);
        s.IsrPerSec = V(_isrRate);

        s.RamTotalGB = TotalRamGB;
        s.RamUsedGB = TotalRamGB - V(_avail) / 1024.0;
        s.StandbyGB = (V(_standbyN) + V(_standbyR) + V(_standbyC)) / 1073741824.0;
        s.ModifiedGB = V(_modified) / 1073741824.0;
        s.CommitPct = V(_commit);
        s.HardFaultsPerSec = V(_pagesIn);

        s.DiskReadMBs = V(_dRead) / 1048576.0;
        s.DiskWriteMBs = V(_dWrite) / 1048576.0;
        s.DiskLatencyMs = V(_dLat) * 1000.0;
        s.DiskQueue = V(_dQueue);

        double rx = 0, tx = 0;
        foreach (var (r, t) in _nics) { rx += V(r); tx += V(t); }
        s.NetDownMbit = rx * 8 / 1_000_000.0;
        s.NetUpMbit = tx * 8 / 1_000_000.0;

        // error/discard counters are running totals: report the increase since the last second
        double errs = 0;
        foreach (var e in _nicErrors) errs += V(e);
        s.NicErrors = double.IsNaN(_lastNicErrors) || errs < _lastNicErrors ? 0 : errs - _lastNicErrors;
        _lastNicErrors = errs;
        s.TcpRetransPerSec = V(_tcpRetrans);
    }

    public void Dispose() { foreach (var c in _all) c.Dispose(); }
}
