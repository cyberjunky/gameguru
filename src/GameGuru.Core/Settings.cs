using System.IO;
using System.Text.Json;

namespace GameGuru.Core;

public sealed class Settings
{
    public static string DataDir { get; } =
#if DEBUG
        AppContext.GetData("GameGuru.DemoFolder") as string ??
#endif
        DataFolder.Choose();

    /// <summary>What Restore puts back. Only an administrator changes it; limited mode shows it.</summary>
    internal static string StateDir =>
#if DEBUG
        AppContext.GetData("GameGuru.DemoFolder") as string ??
#endif
        (DataFolder.IsAdmin ? DataDir : Updates.ProtectedFolder.UserFolder);

    /// <summary>What happened when the data folder was chosen, for the activity log.</summary>
    public static IReadOnlyList<string> DataFolderNotes => DataFolder.Notes;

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
                if (loaded.UpgradeLists()) loaded.Save();
                return loaded;
            }
        }
        catch { /* fall back to defaults */ }
        var s = new Settings { ListsVersion = CurrentListsVersion };
        s.Save();
        return s;
    }

    /// <summary>Adds what is new in the default lists since this file was saved, and keeps the user's own edits.</summary>
    bool UpgradeLists()
    {
        if (ListsVersion >= CurrentListsVersion) return false;
        var d = new Settings();
        AppsToClose = AppsToClose.Union(d.AppsToClose, StringComparer.OrdinalIgnoreCase).ToList();
        ServicesToStop = ServicesToStop.Union(d.ServicesToStop, StringComparer.OrdinalIgnoreCase).ToList();
        // v3: SysMain preloads game files into RAM; pausing it made cold starts slower
        if (ListsVersion < 3)
            ServicesToStop.RemoveAll(s => s.Equals("SysMain", StringComparison.OrdinalIgnoreCase));
        // v4: trigger-start services that Windows restarts on demand (pausing them only causes churn)
        if (ListsVersion < 4)
            ServicesToStop.RemoveAll(s => s is "PcaSvc" or "DPS" or "WdiSystemHost" or "WdiServiceHost");
        // v5: keep Windows Error Reporting running, otherwise crashes leave no trace
        if (ListsVersion < 5)
            ServicesToStop.RemoveAll(s => s.Equals("WerSvc", StringComparison.OrdinalIgnoreCase));
        ListsVersion = CurrentListsVersion;
        return true;
    }

    /// <summary>
    /// Settings from a file that any program could change (see <see cref="DataFolder"/>). Preferences are taken over, and
    /// entries that were removed from the lists stay removed. Added entries, and the Defender step, are left out and named.
    /// </summary>
    internal static (Settings Settings, List<string> LeftOut) Import(string json)
    {
        var d = new Settings { ListsVersion = CurrentListsVersion };
        Settings? old = null;
        try { old = JsonSerializer.Deserialize<Settings>(json); }
        catch (JsonException) { }
        if (old is null) return (d, []);
        var leftOut = new List<string>();

        List<string> Known(List<string>? was, List<string> defaults)
        {
            was ??= [];
            leftOut.AddRange(was.Except(defaults, StringComparer.OrdinalIgnoreCase));
            return defaults.Where(x => was.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        old.AppsToClose ??= [];
        old.ServicesToStop ??= [];
        old.UpgradeLists();
        d.GameExe = old.GameExe ?? d.GameExe;
        d.PingTarget = old.PingTarget ?? d.PingTarget;
        d.AutoFrameCapture = old.AutoFrameCapture;
        d.SensorPolling = old.SensorPolling;
        d.AutoGamingMode = old.AutoGamingMode;
        d.CheckForUpdates = old.CheckForUpdates;
        d.EarlyTriggers = old.EarlyTriggers ?? d.EarlyTriggers;
        d.AppsToClose = Known(old.AppsToClose, d.AppsToClose);
        d.ServicesToStop = Known(old.ServicesToStop, d.ServicesToStop);
        d.ServicePrefixesToStop = Known(old.ServicePrefixesToStop, d.ServicePrefixesToStop);
        d.DefenderExclusions = Known(old.DefenderExclusions, d.DefenderExclusions);
        d.EnabledSteps = old.EnabledSteps?.Where(id => id != "defender").ToList();
        d.KnownSteps = old.KnownSteps;
        if (old.EnabledSteps?.Contains("defender") == true) leftOut.Add("the Defender step");
        return (d, leftOut);
    }

    public void Save() => SaveTo(DataDir);

    internal void SaveTo(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "settings.json"), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string GameProcessName => Path.GetFileNameWithoutExtension(GameExe.Trim());
}
