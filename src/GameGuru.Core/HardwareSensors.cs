using LibreHardwareMonitor.Hardware;

namespace GameGuru.Core;

/// <summary>CPU temperature/power, fans and NVMe temperature via LibreHardwareMonitor (needs admin + PawnIO).</summary>
internal sealed class HardwareSensors : IDisposable
{
    readonly Computer? _pc;
    int _tick;

    public string Status { get; } = "";

    public double CpuTempC { get; private set; } = double.NaN;
    public double CpuPowerW { get; private set; } = double.NaN;
    public double NvmeTempC { get; private set; } = double.NaN;
    public string Fans { get; private set; } = "";

    public HardwareSensors()
    {
        try
        {
            _pc = new Computer
            {
                IsCpuEnabled = true,
                IsMotherboardEnabled = true,
                IsControllerEnabled = true,
                IsStorageEnabled = true,
            };
            _pc.Open();
            Status = "ok";
        }
        catch (Exception ex)
        {
            _pc = null;
            Status = "sensors unavailable: " + ex.Message;
        }
    }

    /// <summary>Call about every 2 seconds. Storage is refreshed less often (SMART reads are slow).</summary>
    public void Update()
    {
        if (_pc == null) return;
        _tick++;
        double cpuTemp = double.NaN, cpuPower = double.NaN, nvme = double.NaN;
        var fans = new List<string>();

        foreach (var hw in _pc.Hardware)
        {
            if (hw.HardwareType == HardwareType.Storage && _tick % 5 != 1)
            {
                // keep previous storage values, avoid frequent SMART polling
                nvme = NvmeTempC;
                continue;
            }
            try { hw.Update(); foreach (var sub in hw.SubHardware) sub.Update(); } catch { continue; }

            foreach (var s in All(hw))
            {
                // 0 means "no access" (no admin / driver), not a real reading
                if (s.Value is not float v || float.IsNaN(v) || v <= 0) continue;
                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu when s.SensorType == SensorType.Temperature:
                        // prefer Tctl/Tdie / package; otherwise max of all
                        if (s.Name.Contains("Tctl") || s.Name.Contains("Tdie") || s.Name.Contains("Package") || double.IsNaN(cpuTemp))
                            cpuTemp = double.IsNaN(cpuTemp) ? v : Math.Max(cpuTemp, v);
                        break;
                    case HardwareType.Cpu when s.SensorType == SensorType.Power && s.Name.Contains("Package"):
                        cpuPower = v;
                        break;
                    // skip the drive's "Warning/Critical Temperature" thresholds, they are limits, not readings
                    case HardwareType.Storage when s.SensorType == SensorType.Temperature
                                                   && !s.Name.Contains("Warning") && !s.Name.Contains("Critical"):
                        nvme = double.IsNaN(nvme) ? v : Math.Max(nvme, v);
                        break;
                }
                if (s.SensorType == SensorType.Fan && v > 0)
                    fans.Add($"{s.Name} {v:0} rpm");
            }
        }
        CpuTempC = cpuTemp;
        CpuPowerW = cpuPower;
        NvmeTempC = nvme;
        Fans = string.Join(" · ", fans.Take(4));
    }

    static IEnumerable<ISensor> All(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return s;
        foreach (var sub in hw.SubHardware)
            foreach (var s in sub.Sensors) yield return s;
    }

    public void Dispose() { try { _pc?.Close(); } catch { } }
}
