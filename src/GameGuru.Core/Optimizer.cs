using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameGuru.Core;

public sealed class OptAction
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public bool Enabled { get; set; }
}

/// <summary>What gaming mode changed, so Restore can put it back.</summary>
public sealed class OptState
{
    public bool Active { get; set; }
    public DateTime AppliedAt { get; set; }
    public string? PreviousPowerScheme { get; set; }
    public List<string> StoppedServices { get; set; } = [];
    public Dictionary<string, int?> Registry { get; set; } = [];        // "HKCU\path|name" -> old value (null = did not exist)
    public List<string> DefenderExclusionsAdded { get; set; } = [];
    public Dictionary<string, int> SetValues { get; set; } = [];      // what gaming mode wrote (Restore skips values you changed since)
    public string? GraphicsPerfStartType { get; set; }               // original start type of GraphicsPerfSvc

    internal const string FileName = "gaming-mode-state.json";

    /// <summary>The registry values that gaming mode changes: Restore writes nothing else, whatever the file says.</summary>
    static readonly string[] KnownValues =
    [
        @"HKCU\System\GameConfigStore|GameDVR_Enabled",
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR|AppCaptureEnabled",
        @"HKLM\SOFTWARE\Microsoft\Windows\Dwm|OverlayTestMode",
    ];

    /// <summary>Reads the file and leaves out what gaming mode cannot have written.</summary>
    internal static OptState Parse(string json)
    {
        OptState? s = null;
        try { s = JsonSerializer.Deserialize<OptState>(json); }
        catch (JsonException) { }
        if (s is null) return new();
        s.StoppedServices ??= [];
        s.DefenderExclusionsAdded ??= [];
        s.Registry = (s.Registry ?? []).Where(x => KnownValues.Contains(x.Key)).ToDictionary();
        s.SetValues = (s.SetValues ?? []).Where(x => KnownValues.Contains(x.Key)).ToDictionary();
        if (!Guid.TryParseExact(s.PreviousPowerScheme, "D", out _)) s.PreviousPowerScheme = null;
        if (s.GraphicsPerfStartType is not ("auto" or "demand" or "disabled")) s.GraphicsPerfStartType = null;
        return s;
    }

    internal void SaveTo(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>Gaming mode: the gaming-mode.ps1 steps, plus undo.</summary>
public sealed class Optimizer
{
    static string StatePath => Path.Combine(Settings.StateDir, OptState.FileName);
    const string UltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    readonly Settings _settings;
    public OptState State { get; private set; }

    public List<OptAction> Actions { get; } =
    [
        new() { Id = "apps", Enabled = true, Title = "Close background apps",
            Detail = "Razer, SteelSeries GG/Sonar, Lenovo Vantage, HWiNFO/Afterburner, browsers, OneDrive, Teams, other launchers. Steam + EA app stay open." },
        new() { Id = "services", Enabled = true, Title = "Pause background services",
            Detail = "Search indexing, telemetry, Windows Update, BITS, Delivery Optimization, Store installs, error reporting, Razer/Lenovo/SteelSeries services. Restore starts them again." },
        new() { Id = "power", Enabled = true, Title = "Ultimate Performance power plan",
            Detail = "No CPU clock-down (min 100%), PCIe link power saving off (GPU), USB selective suspend off (mouse/headset). Restore switches back to your old plan." },
        new() { Id = "gamedvr", Enabled = true, Title = "Game Bar recording off + Windows Game Mode on",
            Detail = "Stops Windows recording the last 30 seconds in the background; Game Mode holds back Windows Update and background work while you play." },
        new() { Id = "gpuperf", Enabled = true, Title = "Block GPU performance counters while playing (GraphicsPerfSvc)",
            Detail = "Windows starts this service whenever something reads per-process GPU statistics (Task Manager, overlays, Game Bar), and reading them makes games hitch, often every few seconds. Restore enables it again. While on, Task Manager shows no GPU columns." },
        new() { Id = "priority", Enabled = false, Title = "Game process priority: High",
            Detail = "Gives the game priority over background work. Off by default: with a CPU-heavy game like BF6 it can starve audio, input and driver threads." },
        new() { Id = "defender", Enabled = false, Title = "Defender: skip scanning the game + shader cache folders",
            Detail = "Defender stays ON; only the Battlefield 6 folder and NVIDIA shader cache are not scanned on every read (a common hitch cause). Restore removes the exclusions. Folders: settings.json > DefenderExclusions." },
        new() { Id = "standby", Enabled = false, Title = "Clear standby memory once",
            Detail = "Empties the Windows file cache. Only useful when free RAM is low; with 32 GB or more it rarely is." },
        new() { Id = "mpo", Enabled = false, Title = "Disable Multi-Plane Overlay (needs reboot)",
            Detail = "Known fix for flicker/stutter with NVIDIA on some Windows 11 setups. Restore turns it back on (also needs reboot)." },
    ];

    public Optimizer(Settings settings)
    {
        _settings = settings;
        State = LoadState();
        if (settings.EnabledSteps is { } on)
        {
            var known = settings.KnownSteps ?? ["apps", "services", "power", "gamedvr", "priority", "defender", "standby", "mpo"];
            foreach (var a in Actions)
                if (known.Contains(a.Id)) a.Enabled = on.Contains(a.Id); // steps added later keep their default
        }
    }

    /// <summary>Remembers which steps are ticked (also used by automatic gaming mode).</summary>
    public void SaveSteps()
    {
        _settings.EnabledSteps = Actions.Where(a => a.Enabled).Select(a => a.Id).ToList();
        _settings.KnownSteps = Actions.Select(a => a.Id).ToList();
        _settings.Save();
    }

    public bool PriorityWanted => State.Active && Actions.First(a => a.Id == "priority").Enabled;

    static OptState LoadState()
    {
        try { if (File.Exists(StatePath)) return OptState.Parse(File.ReadAllText(StatePath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new OptState();
    }

    void SaveState() => State.SaveTo(Settings.StateDir);

    bool On(string id) => Actions.First(a => a.Id == id).Enabled;

    public async Task ApplyAsync(Action<string> log)
    {
        await Task.Run(() =>
        {
            if (!State.Active) State = new OptState { Active = true, AppliedAt = DateTime.Now };

            // services first: stopping a service also ends its helper apps and is recorded for Restore
            if (On("services")) StopServices(log);
            if (On("apps")) CloseApps(log);
            if (On("power")) PowerPlan(log);
            if (On("gamedvr"))
            {
                SetDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0);
                SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
                // Windows Game Mode is turned on but never turned off again by Restore (it is the Windows default)
                using (var gm = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\GameBar", true)) gm.SetValue("AutoGameModeEnabled", 1, RegistryValueKind.DWord);
                State.Registry.Remove(@"HKCU\Software\Microsoft\GameBar|AutoGameModeEnabled");
                log("  [ok] Game Bar background recording off, Windows Game Mode on");
            }
            if (On("gpuperf")) BlockGraphicsPerf(log);
            if (On("defender")) DefenderExclude(log);
            if (On("standby"))
                log(Native.PurgeStandbyList() ? "  [ok] standby memory cleared" : "  [--] could not clear standby memory (needs admin)");
            if (On("mpo"))
            {
                SetDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5);
                log("  [ok] MPO disabled; takes effect after a reboot");
            }
            SaveState();
            log("Gaming mode is ON. Start Steam / Battlefield 6 now.");
            if (On("apps"))
                log("No sound? SteelSeries Sonar was closed: pick your headset/speakers as output device in the taskbar.");
        });
    }

    public async Task RestoreAsync(Action<string> log)
    {
        await Task.Run(() =>
        {
            if (State.PreviousPowerScheme is { } prev)
            {
                PowerCfg("/setactive", prev);
                log($"  [ok] power plan restored");
            }
            foreach (var name in State.StoppedServices.AsEnumerable().Reverse())
            {
                try
                {
                    using var sc = new ServiceController(name);
                    if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                    log($"  [ok] started {name}");
                }
                catch (Exception ex) { log($"  [--] {name}: {ex.Message}"); }
            }
            foreach (var (key, old) in State.Registry)
            {
                var parts = key.Split('|');
                if (parts[1] == "AutoGameModeEnabled") continue; // Windows Game Mode stays as it is
                var root = parts[0].StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser;
                string path = parts[0][5..];
                try
                {
                    using var k = root.CreateSubKey(path, true);
                    if (State.SetValues.TryGetValue(key, out var written) && k.GetValue(parts[1]) is int now && now != written)
                    {
                        log($"  [ok] {parts[1]} left as you changed it");
                        continue;
                    }
                    if (old is int v) k.SetValue(parts[1], v, RegistryValueKind.DWord);
                    else k.DeleteValue(parts[1], false);
                    log($"  [ok] restored {parts[1]}");
                }
                catch (Exception ex) { log($"  [--] {parts[1]}: {ex.Message}"); }
            }
            if (State.GraphicsPerfStartType is { } startType)
            {
                Sc("config", "GraphicsPerfSvc", "start=", startType);
                log("  [ok] GPU performance counters (GraphicsPerfSvc) enabled again");
            }
            foreach (var path in State.DefenderExclusionsAdded)
            {
                log(ChangeExclusion("Remove-MpPreference", path) ? $"  [ok] Defender scans {path} again"
                    : $"  [--] could not remove the Defender exclusion for {path}: check it in Windows Security");
            }
            State = new OptState();
            SaveState();
            log("Back to normal. Closed apps are not restarted: open them yourself, or restart the PC.");
        });
    }

    // -------------------------------------------------------------------------------------

    /// <summary>What gaming mode would close / pause right now.</summary>
    public (List<string> apps, List<string> services) Preview()
    {
#if DEBUG
        if (AppContext.GetData("GameGuru.DemoFolder") is not null) return ([], []);   // not what runs on this PC
#endif
        var apps = _settings.AppsToClose.Where(n => Process.GetProcessesByName(n).Any(p => p.SessionId != 0)).ToList();
        var services = new List<string>();
        foreach (var sc in ServiceController.GetServices())
            using (sc)
                if (sc.Status == ServiceControllerStatus.Running && MatchesService(sc)) services.Add(sc.DisplayName);
        return (apps, services);
    }

    bool MatchesService(ServiceController sc) => MatchesService(_settings, sc);

    /// <summary>False as well when there is no such service.</summary>
    internal static bool MatchesService(Settings settings, string name)
    {
        try { using var sc = new ServiceController(name); return MatchesService(settings, sc); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return false; }
    }

    static bool MatchesService(Settings settings, ServiceController sc) =>
        settings.ServicesToStop.Contains(sc.ServiceName, StringComparer.OrdinalIgnoreCase)
        || settings.ServicePrefixesToStop.Any(p => p.Length > 0 && (sc.DisplayName.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                                                   || sc.ServiceName.StartsWith(p, StringComparison.OrdinalIgnoreCase)));

    void CloseApps(Action<string> log)
    {
        log("Closing background apps…");
        int n = 0;
        foreach (var name in _settings.AppsToClose)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                // only apps in your desktop session; session 0 belongs to services (handled above)
                if (p.SessionId == 0) { p.Dispose(); continue; }
                try { p.Kill(entireProcessTree: true); n++; log($"  [ok] closed {name}"); }
                catch (Exception ex) { log($"  [--] {name}: {ex.Message}"); }
                finally { p.Dispose(); }
            }
        }
        if (n == 0) log("  nothing to close");
    }

    void StopServices(Action<string> log)
    {
        log("Pausing background services…");
        var targets = new List<ServiceController>();
        foreach (var sc in ServiceController.GetServices())
        {
            if (MatchesService(sc) && sc.Status == ServiceControllerStatus.Running) targets.Add(sc);
            else sc.Dispose();
        }
        var stopped = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(targets, sc =>
        {
            try
            {
                sc.Stop(true);
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                stopped.Add(sc.ServiceName);
                log($"  [ok] paused {sc.DisplayName}");
            }
            catch (Exception ex) { log($"  [--] {sc.DisplayName}: {ex.InnerException?.Message ?? ex.Message}"); }
            finally { sc.Dispose(); }
        });
        foreach (var s in stopped)
            if (!State.StoppedServices.Contains(s)) State.StoppedServices.Add(s);
        if (targets.Count == 0) log("  nothing to pause");
    }

    void PowerPlan(Action<string> log)
    {
        log("Switching power plan…");
        string active = PowerCfg("/getactivescheme");
        var cur = Regex.Match(active, "[0-9a-fA-F-]{36}");
        State.PreviousPowerScheme ??= cur.Success ? cur.Value : null;

        string? guid = FindUltimate();
        if (guid == null)
        {
            PowerCfg("-duplicatescheme", UltimateTemplate);
            guid = FindUltimate();
        }
        if (guid != null)
        {
            PowerCfg("/setactive", guid);
            log("  [ok] Ultimate Performance active");
        }
        else
        {
            PowerCfg("/setactive", "SCHEME_MIN");
            log("  [ok] High Performance active (Ultimate not available)");
        }
        PowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PCIEXPRESS", "ASPM", "0");
        PowerCfg("/setacvalueindex", "SCHEME_CURRENT", "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", "0");
        PowerCfg("/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "PROCTHROTTLEMIN", "100");
        PowerCfg("/setactive", "SCHEME_CURRENT");
        log("  [ok] PCIe power saving off, USB suspend off, CPU minimum 100%");

        static string? FindUltimate()
        {
            foreach (var line in PowerCfg("/list").Split('\n'))
                if (line.Contains("Ultimate", StringComparison.OrdinalIgnoreCase))
                {
                    var m = Regex.Match(line, "[0-9a-fA-F-]{36}");
                    if (m.Success) return m.Value;
                }
            return null;
        }
    }

    void DefenderExclude(Action<string> log)
    {
        log("Defender exclusions…");
        var existing = Exclusions()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in _settings.DefenderExclusions)
        {
            string path = Environment.ExpandEnvironmentVariables(raw).TrimEnd('\\');
            if (!Directory.Exists(path)) { log($"  [--] not found: {path}"); continue; }
            if (existing.Contains(path, StringComparer.OrdinalIgnoreCase)) { log($"  [ok] already excluded: {path}"); continue; }
            if (!ChangeExclusion("Add-MpPreference", path)) { log($"  [--] Defender did not accept {path}"); continue; }
            if (!State.DefenderExclusionsAdded.Contains(path)) State.DefenderExclusionsAdded.Add(path);
            log($"  [ok] not scanning {path}");
        }
    }

    static string Exclusions()
    {
        WindowsTools.PowerShell("(Get-MpPreference).ExclusionPath -join \"`n\"", out string list);
        return list;
    }

    static bool ChangeExclusion(string command, string folder) =>
        WindowsTools.PowerShell($"$ErrorActionPreference = 'Stop'; {command} -ExclusionPath $env:GAMEGURU_FOLDER", out _, ("GAMEGURU_FOLDER", folder)) == 0;

    void BlockGraphicsPerf(Action<string> log)
    {
        try
        {
            using var sc = new ServiceController("GraphicsPerfSvc");
            State.GraphicsPerfStartType ??= sc.StartType switch
            {
                ServiceStartMode.Automatic => "auto",
                ServiceStartMode.Disabled => "disabled",
                _ => "demand",
            };
            Sc("config", "GraphicsPerfSvc", "start=", "disabled");
            if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5)); }
            log("  [ok] GPU performance counters blocked (GraphicsPerfSvc disabled until Restore)");
        }
        catch (Exception ex) { log("  [--] GraphicsPerfSvc: " + ex.Message); }
    }

    static void Sc(params string[] args) => WindowsTools.Run("sc.exe", args, out _, 10000);

    public static string PowerCfg(params string[] args)
    {
        WindowsTools.Run("powercfg.exe", args, out string output, 10000);
        return output;
    }

    void SetDword(RegistryKey root, string path, string name, int value)
    {
        string key = (root == Registry.LocalMachine ? "HKLM\\" : "HKCU\\") + path + "|" + name;
        using var k = root.CreateSubKey(path, true);
        if (!State.Registry.ContainsKey(key))
            State.Registry[key] = k.GetValue(name) is int old ? old : null;
        k.SetValue(name, value, RegistryValueKind.DWord);
        State.SetValues[key] = value;
    }

    /// <summary>Sets the game to High priority (anti-cheat may refuse; that is fine).</summary>
    public static bool BoostGame(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.PriorityClass == ProcessPriorityClass.High) return true;
            p.PriorityClass = ProcessPriorityClass.High;
            return true;
        }
        catch { return false; }
    }
}
