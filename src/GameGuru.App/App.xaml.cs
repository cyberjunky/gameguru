using GameGuru.App.Services;
using GameGuru.Core.Config;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace GameGuru.App;

public partial class App : Application
{
    private TrayIcon? _tray;
    private bool _exiting, _shownOnce, _creatingWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            CrashLog.Write("UI", e.Exception);
            e.Handled = true;
            MainWindow?.ShowError("Unexpected error", e.Exception.Message);
        };
        SafeSynchronizationContext.Unhandled = ex => MainWindow?.ShowError("Unexpected error", ex.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write("Fatal", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write("Task", e.Exception);
            e.SetObserved();
        };
    }

    public static new App Current => (App)Application.Current;
    public MainWindow? MainWindow { get; private set; }
    public Engine Engine { get; private set; } = null!;
    public Updater Updates { get; private set; } = null!;
    public DonatePrompt Donate { get; private set; } = null!;
    public static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        Engine = new Engine(dispatcher);
        Donate = new DonatePrompt(Path.Combine(Core.Settings.DataDir, "donate.json"));
        Updates = new Updater(this);

#if DEBUG
        if (Demo.Page is not null)
        {
            MainWindow = new MainWindow();
            MainWindow.Activate();
            _ = Demo.SaveAsync(MainWindow, Engine);
            return;
        }
#endif

        _tray = new TrayIcon(IconPath) { GamingModeOn = () => Engine.Optimizer.State.Active };
        _tray.OpenRequested += ShowMainWindow;
        _tray.ExitRequested += Exit;
        _tray.GamingModeRequested += () => _ = Engine.ApplyAsync();
        _tray.RestoreRequested += () => _ = Engine.RestoreAsync();
        Engine.ModeChanged += UpdateTray;
        Engine.Tick += _ => UpdateTray();
        Engine.Watching += UpdateTray;
        UpdateTray();

        AppInstance.GetCurrent().Activated += (_, _) => dispatcher.TryEnqueue(ShowMainWindow);

        if (Program.StartInTray) Engine.SetLite(true);
        else ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        if (MainWindow is null)
        {
            // Windows can deliver another click on the tray icon while the window is being created.
            if (_creatingWindow) return;
            _creatingWindow = true;
            MainWindow window;
            try { window = new MainWindow(); }
            finally { _creatingWindow = false; }
            MainWindow = window;
            window.Closed += (_, e) =>
            {
                window.SavePlacement();
                if (_exiting) return;
                // Closing the window keeps GameGuru in the notification area, watching for the game.
                e.Handled = true;
                window.AppWindow.Hide();
                Engine.SetLite(true);
            };
        }
        bool first = !_shownOnce;
        bool wasHidden = !MainWindow.AppWindow.IsVisible;
        Engine.SetLite(false);
        MainWindow.AppWindow.Show();
        MainWindow.Activate();
        if (first)
        {
            _shownOnce = true;
            MainWindow.ApplyStartupState();
        }
        MainWindow.BringToFront();
        if (wasHidden) MainWindow.ScheduleDonatePrompt();
        _ = Updates.ShowWhatsNewOnceAsync();
    }

    public new void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        if (MainWindow?.AppWindow.IsVisible == true) MainWindow.SavePlacement();
        Engine.Log("GameGuru closed");
        Engine.Dispose();
        _tray?.Dispose();
        _tray = null;
        MainWindow?.Close();
        base.Exit();
    }

    private void UpdateTray()
    {
        if (_tray is null) return;
        var e = Engine;
        string game = e.GamePid is not null ? $"{e.Settings.GameExe} running" : $"watching for {e.Settings.GameExe}";
        string mode = e.Optimizer.State.Active ? "gaming mode on" : "gaming mode off";
        _tray.Update($"GameGuru – {game}, {mode}");
    }
}
