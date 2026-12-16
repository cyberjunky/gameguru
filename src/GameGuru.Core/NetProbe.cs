using System.Net.NetworkInformation;

namespace GameGuru.Core;

/// <summary>Pings a target once per second; reports latency, jitter and loss over the last minute.</summary>
internal sealed class NetProbe : IDisposable
{
    readonly CancellationTokenSource _cts = new();
    readonly object _lock = new();
    readonly Queue<double> _window = new(); // NaN = lost
    public string Target { get; set; }

    public NetProbe(string target)
    {
        Target = target;
        _ = Task.Run(Loop);
    }

    async Task Loop()
    {
        using var ping = new Ping();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
        {
            double v;
            try
            {
                var r = await ping.SendPingAsync(Target, 1000).ConfigureAwait(false);
                v = r.Status == IPStatus.Success ? r.RoundtripTime : double.NaN;
            }
            catch { v = double.NaN; }
            lock (_lock)
            {
                _window.Enqueue(v);
                while (_window.Count > 60) _window.Dequeue();
            }
        }
    }

    public void Fill(Snapshot s)
    {
        double[] w;
        lock (_lock) w = _window.ToArray();
        if (w.Length == 0) return;
        s.PingMs = w[^1];
        s.LossPct = 100.0 * w.Count(double.IsNaN) / w.Length;
        var ok = w.Skip(Math.Max(0, w.Length - 10)).Where(x => !double.IsNaN(x)).ToArray();
        if (ok.Length >= 2)
        {
            double sum = 0;
            for (int i = 1; i < ok.Length; i++) sum += Math.Abs(ok[i] - ok[i - 1]);
            s.JitterMs = sum / (ok.Length - 1);
        }
    }

    /// <summary>Last ping and loss % over the last minute (used for the router probe).</summary>
    public (double lastMs, double lossPct) Stats()
    {
        double[] w;
        lock (_lock) w = _window.ToArray();
        return w.Length == 0 ? (double.NaN, 0) : (w[^1], 100.0 * w.Count(double.IsNaN) / w.Length);
    }

    /// <summary>IPv4 default gateway (your router) of the active connection.</summary>
    public static string? DefaultGateway()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any))
                ?.ToString();
        }
        catch { return null; }
    }

    public void Dispose() => _cts.Cancel();
}
