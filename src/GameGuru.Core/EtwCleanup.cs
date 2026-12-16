using Microsoft.Diagnostics.Tracing.Session;

namespace GameGuru.Core;

/// <summary>
/// ETW sessions outlive a process that is killed. A forgotten session keeps its providers
/// (graphics, kernel) switched on with nobody reading them: wasted work while gaming, and
/// it blocks a new session with the same name. Stop GameGuru's own leftovers at start-up.
/// </summary>
public static class EtwCleanup
{
    public static List<string> StopStale()
    {
        var stopped = new List<string>();
        try
        {
            foreach (var name in TraceEventSession.GetActiveSessionNames())
            {
                // "GamerGuru": sessions of the build from before the rename
                if (!name.StartsWith("GameGuru", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("GamerGuru", StringComparison.OrdinalIgnoreCase)
                    && !name.StartsWith("GGTest", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    using var s = new TraceEventSession(name, TraceEventSessionOptions.Attach);
                    s.Stop();
                    stopped.Add(name);
                }
                catch { }
            }
        }
        catch { }
        return stopped;
    }
}
