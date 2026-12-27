using System.IO;
using System.Text.Json;

namespace GameGuru.Core;

public sealed class Settings
{
    public static string DataDir { get; } = MigrateLegacyDataDir();

    /// <summary>The app was called GamerGuru until 2026-12-08: move its data folder over once
    /// (gaming-mode-state.json and nvidia-state.json are what Restore needs).</summary>
    static string MigrateLegacyDataDir()
    {
#if DEBUG
        if (AppContext.GetData("GameGuru.DemoFolder") is string demo) return demo;
#endif
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string dir = Path.Combine(local, "GameGuru"), legacy = Path.Combine(local, "GamerGuru");
        try
        {
            if (Directory.Exists(legacy) && !Directory.Exists(dir))
            {
                try { Directory.Move(legacy, dir); }
                catch (IOException)
                {
                    // the old build still has a file open: copy the state files, leave the rest
                    Directory.CreateDirectory(dir);
                    foreach (var f in Directory.EnumerateFiles(legacy, "*.json"))
                        File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), overwrite: false);
                }
            }
        }
        catch { /* start with a fresh folder */ }
        return dir;
    }

    static string FilePath => Path.Combine(DataDir, "settings.json");

    public string GameExe { get; set; } = "bf6.exe";
    public string PingTarget { get; set; } = "1.1.1.1";
    public bool AutoFrameCapture { get; set; } = true;
    /// <summary>Poll CPU temperature/fans (AMD SMU via PawnIO) and NVIDIA stats (NVML). Off = low-impact mode.</summary>
    public bool SensorPolling { get; set; } = true;
    /// <summary>Turn gaming mode on when the game starts and restore when it exits (GameGuru must be running).</summary>
    public bool AutoGamingMode { get; set; } = true;

    /// <summary>Ask GitHub every day whether there is a new version. Only tells; never installs.</summary>
    public bool CheckForUpdates { get; set; }

    /// <summary>Processes that start shortly before the game (anti-cheat launcher): gaming mode turns on
    /// when one of these appears, so it is done before the game itself loads.</summary>
    public List<string> EarlyTriggers { get; set; } = ["EAAntiCheat.GameServiceLauncher"];

    /// <summary>Gaming mode steps that are switched on (ids from Optimizer.Actions). Null = defaults.</summary>
    public List<string>? EnabledSteps { get; set; }
    /// <summary>Step ids that existed when EnabledSteps was saved (newer steps start at their default).</summary>
    public List<string>? KnownSteps { get; set; }

    /// <summary>Processes closed by gaming mode (names without .exe). Same list as gaming-mode.ps1.</summary>
    public List<string> AppsToClose { get; set; } =
    [
        // Razer
        "Razer Synapse", "Razer Synapse 3", "Razer Synapse Service Process", "RazerAppEngine",
        "Razer Central", "RazerCentralService", "RzSynapse", "Razer Cortex", "RazerCortex",
        "GameManagerService", "GameManagerService3",
        // Monitoring / overlays
        "HWiNFO64", "HWiNFO32", "MSIAfterburner", "RTSS", "RTSSHooksLoader64", "EncoderServer",
        "NVIDIA Overlay", "GameBar", "GameBarFTServer", "XboxPcAppFT",
        // Lenovo
        "LenovoVantage", "LenovoVantage-(LenovoServiceBridgeAddin)", "Lenovo.Modern.ImController",
        "Lenovo.Modern.ImController.PluginHost.Device", "LenovoPerformanceTuner",
        // Browsers, sync, chat
        "msedge", "msedgewebview2", "chrome", "firefox", "OneDrive", "Dropbox", "GoogleDriveFS",
        "ms-teams", "Teams", "Widgets", "WidgetService", "PhoneExperienceHost", "Copilot",
        // Other launchers (Steam + EA app stay)
        "EpicGamesLauncher", "EpicWebHelper", "Battle.net", "GalaxyClient", "UbisoftConnect",
        // SteelSeries GG / Sonar
        "SteelSeriesGG", "SteelSeriesGGEZ", "SteelSeriesEngine", "SteelSeriesPrism", "SteelSeriesSonar",
        // Misc
        "UniGetUI", "LSB", "WidgetBoard",
        // NVIDIA app UI/overlay (its background containers are services, see below)
        "NVIDIA app", "NVIDIA Share", "NVIDIA Web Helper", "nvsphelper64",
    ];

    /// <summary>Bump when the default lists change; newer defaults are merged into older settings files.</summary>
    public const int CurrentListsVersion = 5;
    public int ListsVersion { get; set; } // 0 for files written before versioning

    /// <summary>Services paused by gaming mode (restarted again by Restore).</summary>
    public List<string> ServicesToStop { get; set; } =
    [
        "WSearch", "DiagTrack", "dmwappushservice", "wuauserv", "UsoSvc", "BITS", "DoSvc",
        "InstallService", "edgeupdate", "edgeupdatem", "TrkWks", "Spooler", "lfsvc", "MapsBroker", "PhoneSvc", "SSDPSRV", "UDCService",
        // NVIDIA tray icon / control panel helper and NVIDIA app background containers (driver keeps working)
        "NVDisplay.ContainerLocalSystem", "NvContainerLocalSystem",
    ];

    /// <summary>Folders excluded from Defender real-time scanning while gaming mode is on (env vars allowed).</summary>
    public List<string> DefenderExclusions { get; set; } =
    [
        @"C:\Program Files (x86)\Steam\steamapps\common\Battlefield 6",
        @"%LOCALAPPDATA%\NVIDIA\DXCache",
    ];

    /// <summary>Service display-name prefixes that are also paused (vendor helper services).</summary>
    public List<string> ServicePrefixesToStop { get; set; } = ["Razer", "Lenovo", "SteelSeries", "ImController"];

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                if (loaded.ListsVersion < CurrentListsVersion)
                {
                    // add new default entries, keep the user's own edits
                    var d = new Settings();
                    loaded.AppsToClose = loaded.AppsToClose.Union(d.AppsToClose, StringComparer.OrdinalIgnoreCase).ToList();
                    loaded.ServicesToStop = loaded.ServicesToStop.Union(d.ServicesToStop, StringComparer.OrdinalIgnoreCase).ToList();
                    // v3: SysMain preloads game files into RAM; pausing it made cold starts slower
                    if (loaded.ListsVersion < 3)
                        loaded.ServicesToStop.RemoveAll(s => s.Equals("SysMain", StringComparison.OrdinalIgnoreCase));
                    // v4: trigger-start services that Windows restarts on demand (pausing them only causes churn)
                    if (loaded.ListsVersion < 4)
                        loaded.ServicesToStop.RemoveAll(s => s is "PcaSvc" or "DPS" or "WdiSystemHost" or "WdiServiceHost");
                    // v5: keep Windows Error Reporting running, otherwise crashes leave no trace
                    if (loaded.ListsVersion < 5)
                        loaded.ServicesToStop.RemoveAll(s => s.Equals("WerSvc", StringComparison.OrdinalIgnoreCase));
                    loaded.ListsVersion = CurrentListsVersion;
                    loaded.Save();
                }
                return loaded;
            }
        }
        catch { /* fall back to defaults */ }
        var s = new Settings { ListsVersion = CurrentListsVersion };
        s.Save();
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string GameProcessName => Path.GetFileNameWithoutExtension(GameExe.Trim());
}
