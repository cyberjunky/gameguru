using System.Collections.Concurrent;
using System.Diagnostics;

namespace GameGuru.Core;

/// <summary>
/// System-wide hitch detector. A high-priority thread asks to wake every 1 ms with a
/// high-resolution timer. If it wakes much later, the whole machine was stalled
/// (driver DPC/ISR storm, SMI, power-state transition, etc.). These are the hitches
/// that no in-game setting can fix.
/// </summary>
internal sealed class StallDetector : IDisposable
{
    public const double ThresholdMs = 12.0;

    readonly ConcurrentQueue<(DateTime when, double ms)> _events = new();
    readonly Thread _thread;
    volatile bool _stop;

    public StallDetector()
    {
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "StallDetector" };
        _thread.Start();
    }

    void Run()
    {
        var timer = Native.CreateWaitableTimerExW(IntPtr.Zero, null, Native.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Native.TIMER_ALL_ACCESS);
        var sw = Stopwatch.StartNew();
        long last = sw.ElapsedTicks;
        while (!_stop)
        {
            if (timer != IntPtr.Zero)
            {
                long due = -10_000; // 1 ms, relative, in 100 ns units
                Native.SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
                Native.WaitForSingleObject(timer, 100);
            }
            else Thread.Sleep(1);

            long now = sw.ElapsedTicks;
            double ms = (now - last) * 1000.0 / Stopwatch.Frequency;
            last = now;
            if (ms >= ThresholdMs) _events.Enqueue((DateTime.Now, ms));
        }
        if (timer != IntPtr.Zero) Native.CloseHandle(timer);
    }

    public List<(DateTime when, double ms)> Drain()
    {
        var list = new List<(DateTime, double)>();
        while (_events.TryDequeue(out var e)) list.Add(e);
        return list;
    }

    public void Dispose() => _stop = true;
}
