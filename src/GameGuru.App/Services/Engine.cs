using System.Diagnostics;
using System.Security.Principal;
using GameGuru.Core;
using Microsoft.UI.Dispatching;

namespace GameGuru.App.Services;

/// <summary>
/// Everything that keeps running while pages come and go: the 1-second monitor, the stutter recorder,
/// gaming mode with its automation, the priority boost and the activity log. Events arrive on the UI thread.
/// </summary>
public sealed class Engine : IDisposable
{
    public static bool IsAdmin { get; } =
#if DEBUG
        Demo.Page is not null ||
#endif
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    private static readonly object LogFileLock = new();
    private readonly DispatcherQueue _ui;
    private readonly List<string> _log = [];
    private int _boostedPid;
    private bool _gameWasRunning, _autoApplied, _autoBusy;
    private DateTime _gameGoneSince = DateTime.MaxValue;

    public Settings Settings { get; }
    public SystemMonitor Monitor { get; }
    public Recorder Recorder { get; } = new();
    public Optimizer Optimizer { get; }

    /// <summary>A new sample, every second while the window is open (or recording).</summary>
    public event Action<TickData>? Tick;
    /// <summary>Every 2 s while in the tray (only the game is watched then).</summary>
    public event Action? Watching;
    /// <summary>A line was added to the activity log.</summary>
    public event Action<string>? Logged;
    /// <summary>Gaming mode turned on or off, or an apply/restore started or ended.</summary>
    public event Action? ModeChanged;

    public bool Busy { get; private set; }
    public string[] LogLines { get { lock (_log) return [.. _log]; } }
    public int? GamePid => Monitor.GamePid;

    public Engine(DispatcherQueue ui)
    {
        _ui = ui;
        Settings = Settings.Load();
        Optimizer = new Optimizer(Settings);
#if DEBUG
        if (Demo.Page is not null)
        {
            Monitor = new SystemMonitor(Settings, Demo.Samples(120), Demo.Processes(), Demo.GamePid);
            _log.AddRange(Demo.Log);
            return;
        }
#endif

        foreach (string note in Settings.DataFolderNotes) Log(note);
        if (IsAdmin)
            foreach (var name in EtwCleanup.StopStale()) Log($"[ok] stopped leftover trace session \"{name}\"");

        Monitor = new SystemMonitor(Settings);
        Monitor.Tick += d =>
        {
            Recorder.OnTick(d);
            _ui.TryEnqueue(() => OnTick(d));
        };
        Monitor.LiteTick += () => _ui.TryEnqueue(() =>
        {
            _ = AutoGamingModeAsync();
            Watching?.Invoke();
        });
        Monitor.Notice += Log;

        if (IsAdmin && AutoStartTask.Refresh()) Log($"[ok] start-with-Windows task now starts {AutoStartTask.LaunchPath}");
        Log($"GameGuru started ({(IsAdmin ? "administrator" : "limited mode")})");
    }

#if DEBUG
    public void RaiseDemoTick() => Tick?.Invoke(Demo.LastTick());
#endif

    /// <summary>In the tray: only watch for the game (no sensor polling), unless a recording runs.</summary>
    public void SetLite(bool lite) => Monitor.Lite = lite && !Recorder.Active;

    private void OnTick(TickData d)
    {
        if (d.Snap.Frames > 0) Recorder.FrameStatus = "";
        if (d.Snap.GameRunning && Monitor.FrameDiagnostics.Length > 0) Recorder.FrameDiag = Monitor.FrameDiagnostics;
        _ = AutoGamingModeAsync();
        if (Monitor.GamePid is int pid && pid != _boostedPid && Optimizer.PriorityWanted)
        {
            _boostedPid = pid;
            Log(Optimizer.BoostGame(pid) ? $"  [ok] {Settings.GameExe} set to High priority" : $"  [--] could not change {Settings.GameExe} priority (anti-cheat protected)");
        }
        Tick?.Invoke(d);
    }

    // ------------------------------------------------------------ activity log

    /// <summary>Shown on the Gaming mode page and kept in activity.log in the data folder.</summary>
    public void Log(string line)
    {
        try
        {
            lock (LogFileLock)
                File.AppendAllText(Path.Combine(Settings.DataDir, "activity.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string shown = $"{DateTime.Now:HH:mm:ss}  {line}";
        lock (_log)
        {
            _log.Add(shown);
            if (_log.Count > 500) _log.RemoveRange(0, _log.Count - 500);
        }
        _ui.TryEnqueue(() =>
        {
            Recorder.GamingModeOn = Optimizer.State.Active;
            Logged?.Invoke(shown);
        });
    }

    // ------------------------------------------------------------ gaming mode

    public async Task ApplyAsync()
    {
        if (Busy) return;
        SetBusy(true);
        try
        {
            await Optimizer.ApplyAsync(Log);
            _boostedPid = 0;
        }
        catch (Exception ex) { Log("Error: " + ex.Message); }
        finally { SetBusy(false); }
    }

    public async Task RestoreAsync()
    {
        if (Busy) return;
        SetBusy(true);
        try { await Optimizer.RestoreAsync(Log); }
        catch (Exception ex) { Log("Error: " + ex.Message); }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool busy)
    {
        Busy = busy;
        ModeChanged?.Invoke();
    }

    /// <summary>Game (or its anti-cheat launcher) started → gaming mode on; gone for 15 s → restore, only if this turned it on.</summary>
    private async Task AutoGamingModeAsync()
    {
        bool gameUp = Monitor.GamePid != null;
        bool running = gameUp || Settings.EarlyTriggers.Any(n =>
        {
            var ps = Process.GetProcessesByName(n);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        });
        if (running) _gameGoneSince = DateTime.MaxValue;
        else if (_gameWasRunning) _gameGoneSince = DateTime.Now;
        _gameWasRunning = running;

        if (!Settings.AutoGamingMode || !IsAdmin || _autoBusy || Busy) return;
        try
        {
            _autoBusy = true;
            if (running && !Optimizer.State.Active)
            {
                Log(gameUp ? $"{Settings.GameExe} started: turning on gaming mode automatically…"
                           : "Game launcher started: turning on gaming mode before the game loads…");
                await ApplyAsync();
                _autoApplied = true;
            }
            else if (!running && _autoApplied && Optimizer.State.Active && DateTime.Now - _gameGoneSince > TimeSpan.FromSeconds(15))
            {
                Log($"{Settings.GameExe} closed: restoring normal mode…");
                await RestoreAsync();
                _autoApplied = false;
            }
        }
        finally { _autoBusy = false; }
    }

    public void SaveSettings()
    {
        Settings.Save();
        Monitor.SetPingTarget(Settings.PingTarget);
    }

    public void Dispose()
    {
        if (Recorder.Active) { try { Recorder.Stop(); } catch (Exception) { } }
        Monitor.Dispose();
    }
}
