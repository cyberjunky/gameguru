using System.Diagnostics;
using System.Globalization;

namespace GameGuru.Core;

/// <summary>
/// Reads NVIDIA GPU stats from one long-running nvidia-smi process in loop mode (one
/// driver session, polled every 2 s) instead of starting a new process every second.
/// Frequent GPU polling by monitoring tools is itself a known stutter cause.
/// </summary>
internal sealed class NvidiaSmi : IDisposable
{
    const string Fields = "utilization.gpu,temperature.gpu,fan.speed,clocks.gr,clocks.mem,power.draw,power.limit," +
                          "memory.used,memory.total,pcie.link.gen.current,clocks_event_reasons.active";

    Process? _proc;
    volatile string[]? _last;
    public bool Available { get; private set; }

    bool _failed;

    public void Start()
    {
        if (_failed) return;
        try
        {
            var psi = new ProcessStartInfo(WindowsTools.PathOf("nvidia-smi.exe"),
                $"--query-gpu={Fields} --format=csv,noheader,nounits -lms 2000")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            _proc = Process.Start(psi);
            if (_proc == null) return;
            Available = true;
            _proc.OutputDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                var parts = e.Data.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length >= 11) _last = parts;
            };
            _proc.BeginOutputReadLine();
            _proc.BeginErrorReadLine();
        }
        catch { Available = false; _failed = true; }
    }

    static double D(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

    public void Fill(Snapshot s)
    {
        var p = _last;
        if (p == null) return;
        s.GpuPct = D(p[0]);
        s.GpuTempC = D(p[1]);
        s.GpuFanPct = D(p[2]);
        s.GpuClockMHz = D(p[3]);
        s.GpuMemClockMHz = D(p[4]);
        s.GpuPowerW = D(p[5]);
        s.GpuPowerLimitW = D(p[6]);
        s.VramUsedMB = D(p[7]);
        s.VramTotalMB = D(p[8]);
        s.PcieGen = (int)(double.IsNaN(D(p[9])) ? 0 : D(p[9]));
        s.GpuLimits = DecodeReasons(p[10]);
    }

    /// <summary>Decodes the clock event reason bitmask into the reasons that matter for gaming.</summary>
    public static string DecodeReasons(string hex)
    {
        if (!ulong.TryParse(hex.Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var m)) return "";
        var r = new List<string>();
        if ((m & 0x04) != 0) r.Add("power limit");
        if ((m & 0x08) != 0) r.Add("HW slowdown");
        if ((m & 0x20) != 0) r.Add("SW thermal");
        if ((m & 0x40) != 0) r.Add("HW thermal");
        if ((m & 0x80) != 0) r.Add("power brake");
        return string.Join(", ", r);
    }

    public bool Running => _proc is { HasExited: false };

    public void Stop()
    {
        try { if (_proc is { HasExited: false }) _proc.Kill(); } catch { }
        _proc?.Dispose();
        _proc = null;
        _last = null;
    }

    public void Dispose() => Stop();
}
