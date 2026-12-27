#if DEBUG
#pragma warning disable CsWinRT1032 // about AOT, which this app does not use
using System.Globalization;
using System.Text.Json;
using GameGuru.Core;

namespace GameGuru.App.Services;

/// <summary>
/// Debug builds only, GameGuru.exe --demo &lt;page&gt; &lt;picture.png&gt;: draws a page with a made-up PC and game for the README, and
/// exits. Nothing is measured and nothing about this PC is shown. The findings are the analyser's own, from made-up samples.
/// </summary>
public static class Demo
{
    public static string? Page { get; private set; }
    private static string s_picture = "";
    private static readonly DateTime Now = DateTime.Today.AddHours(20).AddMinutes(58);
    public const int GamePid = 14820;

    public static bool Prepare(string[] args)
    {
        int i = Array.IndexOf(args, "--demo");
        if (i < 0 || i + 2 >= args.Length) return false;
        Page = args[i + 1];
        s_picture = Path.GetFullPath(args[i + 2]);
        string folder = Path.Combine(Path.GetTempPath(), "gameguru-demo", Page);
        Directory.CreateDirectory(folder);
        AppContext.SetData("GameGuru.DemoFolder", folder);   // before Settings is used
        File.WriteAllText(Path.Combine(folder, "gaming-mode-state.json"), JsonSerializer.Serialize(new OptState { Active = true, AppliedAt = Now.AddMinutes(-41) }));
        // The pictures go into an English README, whatever this PC uses.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        return true;
    }

    /// <summary>One sample per second. Every 12 seconds a helper program wakes up and the game hitches.</summary>
    public static List<Snapshot> Samples(int seconds)
    {
        var random = new Random(6);
        double Around(double value, double spread) => value + (random.NextDouble() * 2 - 1) * spread;
        var list = new List<Snapshot>();
        for (int i = 0; i < seconds; i++)
        {
            bool hitch = i % 12 == 7;
            double wave = Math.Sin(i / 14.0);
            double fps = Around(hitch ? 121 : 141, 3);
            list.Add(new Snapshot
            {
                Time = Now.AddSeconds(i - seconds),
                CpuPct = Around(46 + 6 * wave, 4), CpuMaxCorePct = Around(hitch ? 93 : 78, 4), CpuClockMHz = Around(5150, 40), CpuPerfPct = 121, CpuTempC = Around(71, 2), CpuPowerW = Around(104, 5),
                DpcPct = Around(0.3, 0.1), IsrPct = Around(0.1, 0.05), Fans = "CPU fan 1240 rpm · case 860 rpm",
                RamUsedGB = Around(21.4, 0.1), RamTotalGB = 32, StandbyGB = 8, CommitPct = 58, HardFaultsPerSec = Around(14, 10),
                DiskReadMBs = Around(6, 5), DiskWriteMBs = Around(1.2, 1), DiskLatencyMs = Around(0.6, 0.3), NvmeTempC = 47,
                NetDownMbit = Around(1.9, 0.4), NetUpMbit = Around(0.6, 0.2), PingMs = Math.Round(Around(12, 1.4)), JitterMs = Around(1.1, 0.4), RouterPingMs = 0.4,
                GpuPct = Around(hitch ? 71 : 92, 3), GpuTempC = Around(66, 1), GpuFanPct = 48, GpuClockMHz = Around(2790, 15), GpuMemClockMHz = 11200, GpuPowerW = Around(268, 8), GpuPowerLimitW = 320,
                VramUsedMB = Around(12650 + 200 * wave, 60), VramTotalMB = 16384, SharedGpuMemMB = Around(610, 15), PcieGen = 4,
                GameRunning = true, GameGpuPct = 90, GameVramMB = Around(10900 + 200 * wave, 50), GameSharedMB = Around(430, 10), GameRamMB = Around(11800, 60), GameCpuPct = Around(38, 3),
                Stalls = i % 60 == 31 ? 1 : 0, WorstStallMs = i % 60 == 31 ? 22 : 0,
                Frames = (int)fps, Fps = fps, AvgFrameMs = 1000 / fps, MaxFrameMs = hitch ? Around(47, 6) : Around(9.5, 1), FrameSpikes = hitch ? 2 : 0,
                TopProcs = hitch ? "RgbHelper 6.8%, Discord 1.1%" : "Discord 1.1%, steam 0.6%",
            });
        }
        return list;
    }

    private static TickData Tick(Snapshot s)
    {
        var frames = Enumerable.Range(0, s.Frames).Select(i => i < s.FrameSpikes ? s.MaxFrameMs - i * 4 : 1000.0 / s.Fps + Math.Sin(i * 1.7) * 0.6).ToList();
        return new TickData { Snap = s, Stalls = s.Stalls > 0 ? [(s.Time, s.WorstStallMs)] : [], Frames = frames };
    }

    public static List<ProcInfo> Processes()
    {
        static ProcInfo P(int pid, string name, double cpu, double ram, double disk = 0, double gpu = 0, double vram = 0, double shared = 0) =>
            new() { Pid = pid, Name = name, CpuPct = cpu, RamMB = ram, DiskMBs = disk, GpuPct = gpu, VramMB = vram, SharedMB = shared };
        return
        [
            P(GamePid, "bf6", 38.2, 11812, 5.41, 90.4, 10960, 431), P(7716, "RgbHelper", 6.8, 214, 0.02), P(2304, "dwm", 1.9, 168, 0, 3.1, 742, 88),
            P(9120, "Discord", 1.1, 486, 0.01, 0.6, 212, 40), P(4, "System", 0.9, 2, 0.35), P(6244, "steam", 0.6, 192, 0.04, 0, 38, 12),
            P(11932, "msedge", 0.5, 734, 0.03, 0.2, 318, 64), P(3388, "MsMpEng", 0.4, 262, 0.12), P(8060, "explorer", 0.3, 221, 0, 0.1, 96, 24),
            P(5172, "audiodg", 0.3, 31), P(10436, "OneDrive", 0.2, 148, 0.05), P(12744, "EADesktop", 0.2, 305, 0.01, 0, 74, 18), P(1896, "svchost", 0.1, 58), P(1440, "WUDFHost", 0.1, 16),
            P(9904, "SearchHost", 0, 176, 0, 0, 52, 20), P(1012, "lsass", 0, 24), P(2788, "spoolsv", 0, 14), P(6600, "NVDisplay.Container", 0, 46, 0, 0, 28, 6),
        ];
    }

    public static readonly string[] Log =
    [
        "20:16:52  GameGuru started (administrator)", "20:17:04  bf6.exe started: turning on gaming mode automatically…", "20:17:04  Pausing background services…",
        "20:17:05    [ok] paused Windows Search", "20:17:05    [ok] paused Windows Update", "20:17:06    [ok] paused Delivery Optimization", "20:17:06  Closing background apps…",
        "20:17:06    [ok] closed OneDrive", "20:17:07    [ok] closed ms-teams", "20:17:07  Switching power plan…", "20:17:08    [ok] Ultimate Performance active",
        "20:17:08    [ok] PCIe power saving off, USB suspend off, CPU minimum 100%", "20:17:08    [ok] Game Bar background recording off, Windows Game Mode on",
        "20:17:08  Gaming mode is ON. Start Steam / Battlefield 6 now.",
    ];

    /// <summary>A report by the real recorder and analyser, about a made-up session of 25 minutes.</summary>
    public static string Report()
    {
        var recorder = new Recorder { GamingModeOn = true };
        recorder.Start();
        foreach (var s in Samples(25 * 60)) recorder.OnTick(Tick(s));
        string report = recorder.Stop(), started = Now.AddMinutes(-25).ToString("yyyy-MM-dd_HH-mm-ss");
        return report.Replace(recorder.Folder, @"C:\Users\Alex\AppData\Local\GameGuru\sessions\" + started)
                     .Replace($"{recorder.Started:yyyy-MM-dd HH:mm}", $"{Now.AddMinutes(-25):yyyy-MM-dd HH:mm}");
    }

    public static TickData LastTick() => Tick(Samples(120)[^1]);

    public static async Task SaveAsync(MainWindow window, Engine engine)
    {
        int code = 0;
        try
        {
            await Task.Delay(800);
            engine.RaiseDemoTick();
            await Task.Delay(1200);   // transitions
            var root = (Microsoft.UI.Xaml.Controls.Panel)window.Content;
            root.Background = Helpers.Ui.Res("SolidBackgroundFillColorBaseBrush");   // in place of Mica
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await bitmap.RenderAsync(root);
            byte[] pixels = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await bitmap.GetPixelsAsync());
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
            await encoder.FlushAsync();
            await using var target = File.Create(s_picture);
            await stream.AsStreamForRead().CopyToAsync(target);
        }
        catch (Exception ex) { CrashLog.Write("Screenshot", ex); code = 1; }
        Environment.Exit(code);
    }
}
#endif
