namespace GameGuru.Core;

/// <summary>One second of system state. NaN = not available.</summary>
public sealed class Snapshot
{
    public DateTime Time { get; init; }
    public bool SensorsOff;

    // CPU
    public double CpuPct, CpuMaxCorePct, CpuClockMHz, CpuPerfPct = double.NaN, CpuTempC = double.NaN, CpuPowerW = double.NaN;
    public double DpcPct, IsrPct, DpcPerSec, IsrPerSec;
    public string Fans = "";

    // Memory
    public double RamUsedGB, RamTotalGB, StandbyGB, ModifiedGB, CommitPct, HardFaultsPerSec;

    // Disk
    public double DiskReadMBs, DiskWriteMBs, DiskLatencyMs, DiskQueue, NvmeTempC = double.NaN;

    // Network
    public double NetDownMbit, NetUpMbit, PingMs = double.NaN, JitterMs = double.NaN, LossPct;
    public double RouterPingMs = double.NaN, RouterLossPct;   // ping to the default gateway (local network)
    public double NicErrors;                                   // NIC errors + discarded packets in this second
    public double TcpRetransPerSec;

    // GPU
    public double GpuPct = double.NaN, GpuTempC = double.NaN, GpuFanPct = double.NaN, GpuClockMHz = double.NaN, GpuMemClockMHz = double.NaN;
    public double GpuPowerW = double.NaN, GpuPowerLimitW = double.NaN, VramUsedMB = double.NaN, VramTotalMB = double.NaN;
    public double SharedGpuMemMB = double.NaN;          // system RAM used by the GPU (spill-over)
    public int PcieGen;
    public string GpuLimits = "";                      // active clock limit reasons

    // Game
    public bool GameRunning;
    public double GameGpuPct = double.NaN;      // from Windows GPU counters (no NVIDIA polling)
    public double GameVramMB = double.NaN, GameSharedMB = double.NaN, GameRamMB = double.NaN, GameCpuPct = double.NaN;

    // Stalls (system-wide hitches measured by our own timer thread)
    public int Stalls;
    public double WorstStallMs;

    // Frames (own ETW present tracing)
    public int Frames;
    public double Fps = double.NaN, AvgFrameMs = double.NaN, MaxFrameMs = double.NaN;
    public int FrameSpikes;

    // Top CPU processes at this moment (for "who was busy during the spike")
    public string TopProcs = "";
}
