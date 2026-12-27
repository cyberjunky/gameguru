using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GameGuru.App.Native;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace GameGuru.App;

public static partial class Program
{
    /// <summary>Started at sign-in (--minimized from the scheduled task): stay in the notification area.</summary>
    public static bool StartInTray { get; private set; }

    /// <summary>--page &lt;name&gt;: open on this page.</summary>
    public static string? StartPage { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
#if DEBUG
        if (Demo.Prepare(args))
        {
            StartPage = Demo.Page;
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                SynchronizationContext.SetSynchronizationContext(new SafeSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App();
            });
            return 0;
        }
#endif
        // Diagnostic switches run without a window.
        if (Cli.Run(args) is int code) return code;

        WinRT.ComWrappersSupport.InitializeComWrappers();
        StartInTray = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase) || args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        StartPage = Argument(args, "--page");
        AutoStartTask.LaunchPath = LaunchPath;

        // A second start brings the running one to the front. It usually runs as administrator, so this start
        // (as the normal user) signals it through an event that allows exactly that.
        if (!StartInTray && ShowSignal.SignalRunning()) return 0;

        // GameGuru needs administrator rights for ETW tracing, services and the NVIDIA profile: ask once.
        // Declined: run in limited mode.
        if (!Engine.IsAdmin && !args.Contains("--no-elevate") && RelaunchElevated(args)) return 0;

        // A normal and an administrator instance are different keys: Windows does not let them talk to each other.
        var instance = AppInstance.FindOrRegisterForKey(Engine.IsAdmin ? "GameGuru.Administrator" : "GameGuru.User");
        if (!instance.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            Task.Run(() => instance.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }

        Application.Start(p =>
        {
            // Exceptions from async event handlers are reported instead of ending the process.
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new SafeSynchronizationContext(dispatcher));
            var app = new App();
            ShowSignal.Listen(() => dispatcher.TryEnqueue(app.ShowMainWindow));
        });
        return 0;
    }

    private static string? Argument(string[] args, string name)
    {
        int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private const int AppModelErrorNoPackage = 15700;

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint length, nint name);

    public static bool IsPackaged
    {
        get
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, 0) != AppModelErrorNoPackage;
        }
    }

    /// <summary>The installed app is started by its alias, so that it keeps its package identity; a development build by its exe.</summary>
    public static string LaunchPath => !IsPackaged ? Environment.ProcessPath!
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "GameGuru.exe");

    /// <summary>Starts this app again through UAC. Returns false if the user declined.</summary>
    public static bool RelaunchElevated(IEnumerable<string>? args = null)
    {
        try
        {
            var start = new ProcessStartInfo(LaunchPath) { UseShellExecute = true, Verb = "runas" };
            foreach (string a in args ?? []) start.ArgumentList.Add(a);
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Win32Exception) { return false; }   // ERROR_CANCELLED
    }
}
