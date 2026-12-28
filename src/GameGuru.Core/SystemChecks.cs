using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace GameGuru.Core;

/// <summary>One-click health check of settings that commonly cause stutter.</summary>
public static class SystemChecks
{
    public static List<Finding> Run(Settings settings, bool isAdmin)
    {
        var r = new List<Finding>();
        void Add(Severity s, string t, string d) => r.Add(new(s, t, d));
        T? Try<T>(Func<T> f) { try { return f(); } catch { return default; } }

        // Admin
        Add(isAdmin ? Severity.Good : Severity.Warn, isAdmin ? "Running as administrator" : "Not running as administrator",
            isAdmin ? "All sensors and optimizations available." : "CPU temperature and gaming mode need admin. Restart GameGuru and accept the prompt.");

        // Power plan
        string plan = Optimizer.PowerCfg("/getactivescheme").Trim();
        string planName = plan.Contains('(') ? plan[(plan.LastIndexOf('(') + 1)..].TrimEnd(')') : plan;
        bool fast = planName.Contains("Ultimate", StringComparison.OrdinalIgnoreCase) || planName.Contains("High", StringComparison.OrdinalIgnoreCase);
        Add(fast ? Severity.Good : Severity.Warn, $"Power plan: {planName}", fast ? "Good for gaming." : "Apply Gaming mode to switch to Ultimate Performance.");

        // Memory integrity (HVCI)
        int hvci = Try(() => (int?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0) ?? 0);
        Add(hvci == 1 ? Severity.Warn : Severity.Good, "Memory Integrity (Core isolation): " + (hvci == 1 ? "ON" : "off"),
            hvci == 1 ? "Costs some CPU performance and can add frame-time spikes in games. Trade-off: it is a security feature. Turn off in Windows Security > Device security > Core isolation, then reboot, if you accept that."
                      : "No virtualisation overhead.");

        // HAGS
        int hags = Try(() => (int?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 0) ?? 0);
        Add(hags == 2 ? Severity.Good : Severity.Info, "Hardware-accelerated GPU scheduling: " + (hags == 2 ? "ON" : hags == 1 ? "off" : "Windows default"),
            "Needed for DLSS Frame Generation. Settings > System > Display > Graphics > Advanced. If you see stutter WITH it on, test once with it off.");

        // Game Mode
        int gm = Try(() => (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) ?? 1);
        Add(gm == 1 ? Severity.Good : Severity.Warn, "Windows Game Mode: " + (gm == 1 ? "ON" : "off"),
            gm == 1 ? "Windows holds back updates/background work while you play." : "Turn on: Settings > Gaming > Game Mode.");

        // Game DVR
        int dvr = Try(() => (int?)Registry.GetValue(@"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_Enabled", 1) ?? 1);
        Add(dvr == 0 ? Severity.Good : Severity.Warn, "Game Bar background recording: " + (dvr == 0 ? "off" : "ON"),
            dvr == 0 ? "Good." : "Constantly records video in the background. Gaming mode turns it off.");

        // MPO
        int mpo = Try(() => (int?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 0) ?? 0);
        Add(Severity.Info, "Multi-Plane Overlay: " + (mpo == 5 ? "disabled" : "Windows default (on)"),
            "If you see flicker or regular stutters in borderless/windowed mode, try the 'Disable Multi-Plane Overlay' step in Gaming mode (needs a reboot).");

        // NVIDIA driver + PCIe capability
        var smi = Try(() => RunCmd(WindowsTools.PathOf("nvidia-smi.exe"), "--query-gpu=name,driver_version,pcie.link.gen.max,pcie.link.width.max,memory.total --format=csv,noheader"));
        if (!string.IsNullOrWhiteSpace(smi))
        {
            var p = smi.Split(',', StringSplitOptions.TrimEntries);
            Add(Severity.Info, $"{p[0]}  driver {p.ElementAtOrDefault(1)}", "Keep the NVIDIA driver up to date (BF6 gets fixes in Game Ready drivers). For a clean reinstall use DDU in safe mode.");
            if (int.TryParse(p.ElementAtOrDefault(2), out var gen) && int.TryParse(p.ElementAtOrDefault(3), out var w))
                Add(gen >= 4 && w >= 16 ? Severity.Good : Severity.Bad, $"GPU slot: up to PCIe Gen{gen} x{w}",
                    gen >= 4 && w >= 16 ? "Full bandwidth (the link idles at Gen1 to save power; that is normal)." : "Card is not getting full bandwidth: check BIOS slot settings and seating.");
        }
        else Add(Severity.Warn, "nvidia-smi not found", "GPU stats need the NVIDIA driver.");

        // NVIDIA shader cache
        var dx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA", "DXCache");
        double cacheGB = Try(() => Directory.Exists(dx) ? new DirectoryInfo(dx).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1073741824.0 : 0);
        Add(Severity.Info, $"NVIDIA shader cache: {cacheGB:0.00} GB",
            "Set NVIDIA Control Panel > Manage 3D settings > Shader Cache Size = Unlimited (or 100 GB). If the cache is full, BF6 recompiles shaders every match and stutters.");

        // RAM
        var mods = Try(() =>
        {
            using var s = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
            return s.Get().Cast<ManagementObject>().Select(o => (cap: Convert.ToDouble(o["Capacity"]) / 1073741824.0,
                rated: Convert.ToInt32(o["Speed"] ?? 0), conf: Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0))).ToList();
        });
        if (mods is { Count: > 0 })
        {
            int conf = mods.Min(m => m.conf), rated = mods.Max(m => m.rated);
            Add(conf >= rated ? Severity.Good : Severity.Warn, $"RAM: {mods.Count} × {mods[0].cap:0} GB @ {conf} MT/s (rated {rated})",
                conf >= rated ? "Running at rated speed." : "RAM runs below its rated speed: check BIOS memory settings.");
        }

        // NUMA
        if (Native.GetNumaHighestNodeNumber(out var numa))
            Add(numa == 0 ? Severity.Good : Severity.Warn, $"NUMA nodes: {numa + 1}",
                numa == 0 ? "Single memory domain: best for games." : "Games can stutter when threads hop between NUMA nodes. In BIOS set memory interleaving / NPS to 1 (single node).");

        // Uptime
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        Add(up.TotalDays > 3 ? Severity.Warn : Severity.Good, $"Uptime: {up.Days} d {up.Hours} h",
            up.TotalDays > 3 ? "Restart before a gaming session: clears leaked memory, driver state and pending updates." : "Recently restarted.");

        // Disk space
        var c = Try(() => new DriveInfo("C"));
        if (c != null)
        {
            double freePct = 100.0 * c.AvailableFreeSpace / c.TotalSize;
            Add(freePct < 10 ? Severity.Bad : freePct < 20 ? Severity.Warn : Severity.Good,
                $"C: free {c.AvailableFreeSpace / 1073741824.0:0} GB ({freePct:0}%)",
                freePct < 20 ? "Low free space slows the SSD and shader cache. Free up space." : "Enough free space.");
        }

        // Network adapter
        var nic = Try(() => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.GetIPProperties().GatewayAddresses.Count > 0)
            .OrderByDescending(n => n.Speed).FirstOrDefault());
        if (nic != null)
        {
            bool wifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            Add(wifi ? Severity.Warn : Severity.Good, $"Network: {nic.Description} ({nic.Speed / 1_000_000} Mbit{(wifi ? ", Wi-Fi" : "")})",
                wifi ? "Wi-Fi adds latency spikes and driver DPCs. Use a cable for BF6 if you can." : "Wired connection.");
        }

        // Network card details: power saving, energy-efficient Ethernet, driver age, MTU, IPv6
        if (nic != null && nic.NetworkInterfaceType != NetworkInterfaceType.Wireless80211)
        {
            try
            {
                using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}");
                foreach (var sub in cls?.GetSubKeyNames() ?? [])
                {
                    using var k = cls!.OpenSubKey(sub);
                    if (!string.Equals(k?.GetValue("NetCfgInstanceId") as string, nic.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    var pnp = k!.GetValue("PnPCapabilities");
                    bool mayTurnOff = pnp is not int p || (p & 0x10) == 0;
                    Add(mayTurnOff ? Severity.Info : Severity.Good, "Network card power saving: " + (mayTurnOff ? "Windows may turn it off" : "off"),
                        mayTurnOff ? "Device Manager > network card > Power Management: untick 'Allow the computer to turn off this device'. Mostly matters for sleep, but rules out link drops."
                                   : "Windows will not power the network card down.");
                    string eee = k.GetValue("*EEE") as string ?? "";
                    if (eee == "1")
                        Add(Severity.Warn, "Energy-Efficient Ethernet: ON", "Can add latency spikes when the link wakes. Turn it off in the adapter's Advanced settings.");
                    if (DateTime.TryParse(k.GetValue("DriverDate") as string, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dd) && dd < DateTime.Now.AddYears(-2))
                        Add(Severity.Info, $"Network driver from {dd:yyyy-MM-dd} ({k.GetValue("DriverVersion")})",
                            "Over 2 years old. Check the motherboard/Lenovo or Marvell site for a newer driver.");
                }
            }
            catch { }
            int mtu4 = Try(() => nic.GetIPProperties().GetIPv4Properties()?.Mtu ?? 0);
            int mtu6 = Try(() => nic.GetIPProperties().GetIPv6Properties()?.Mtu ?? 0);
            Add(Severity.Good, $"MTU: IPv4 {mtu4}, IPv6 {mtu6}",
                "Fine for games: game packets are small (well under 1400 bytes), so MTU does not cause lag. Do not lower it manually.");
            bool v6 = Try(() => nic.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                                                                               && !a.Address.IsIPv6LinkLocal && !a.Address.IsIPv6SiteLocal
                                                                               && !a.Address.ToString().StartsWith("fd", StringComparison.OrdinalIgnoreCase)));
            Add(Severity.Info, "IPv6: " + (v6 ? "available (and preferred by Windows)" : "not available"),
                v6 ? "EA's servers are reached over IPv4 (they publish no IPv6 addresses), so BF6 plays over IPv4 either way. No change needed."
                   : "BF6 uses IPv4.");
        }

        // Known hogs running now
        var running = settings.AppsToClose.Where(n => Process.GetProcessesByName(n).Length > 0).ToList();
        Add(running.Count == 0 ? Severity.Good : Severity.Warn, $"Background apps running: {running.Count}",
            running.Count == 0 ? "None of the known hitch-causing apps are running." : string.Join(", ", running) + ". Gaming mode closes them.");

        // Background services running now
        var svc = new[] { "WSearch", "SysMain", "wuauserv", "BITS", "DoSvc", "DiagTrack" }
            .Where(n => Try(() => { using var s = new System.ServiceProcess.ServiceController(n); return s.Status == System.ServiceProcess.ServiceControllerStatus.Running; }))
            .ToList();
        Add(svc.Count == 0 ? Severity.Good : Severity.Info, $"Background services running: {(svc.Count == 0 ? "none" : string.Join(", ", svc))}",
            "Gaming mode pauses these until restore or restart.");

        return r.OrderByDescending(x => x.Severity).ToList();
    }

    static string RunCmd(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit(5000);
        return o.Trim();
    }
}
