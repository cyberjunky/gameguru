using System.Diagnostics.Eventing.Reader;

namespace GameGuru.Core;

/// <summary>One Windows event log entry, with a priority and (for known hardware/power events) a plain-language hint.</summary>
public sealed record SysEvent(DateTime Time, string Log, Severity Severity, string Level, int Id, string Source, string Message, string Hint, bool Hardware)
{
    public string FirstLine => Message.Split('\n', 2)[0].Trim();
}

/// <summary>Reads the Windows System and Application event logs (what Event Viewer shows).</summary>
public static class SystemEvents
{
    /// <summary>Events that point at power, crashes or hardware: shown first and with a hint.</summary>
    static string? KnownHint(string source, int id, IReadOnlyDictionary<string, string> data) => (source, id) switch
    {
        ("Microsoft-Windows-Kernel-Power", 41) => data.GetValueOrDefault("BugcheckCode") is "0" or null
            ? "Power was cut without a crash (no blue screen" + (data.GetValueOrDefault("PowerButtonTimestamp") is "0" or null ? ", no power-button press" : "") +
              "). Typical for the power supply's protection tripping (e.g. Lenovo S018 / 12 V), a loose power cable or a hard hang."
            : $"Restart after a crash (bug check {data.GetValueOrDefault("BugcheckCode")}). See the BugCheck event at the same time.",
        ("EventLog", 6008) => "Windows confirms the previous shutdown was unexpected.",
        ("EventLog", 6005) or ("EventLog", 6006) => null,
        ("Microsoft-Windows-WHEA-Logger", 17) or ("Microsoft-Windows-WHEA-Logger", 47) =>
            "Corrected hardware error (fixed automatically). Occasional ones are harmless; many in a row point at that device, its slot or its driver." + VendorHint(data),
        ("Microsoft-Windows-WHEA-Logger", 18) or ("Microsoft-Windows-WHEA-Logger", 19) or ("Microsoft-Windows-WHEA-Logger", 1) =>
            "Hardware error the system could not fully correct (CPU, memory or PCIe). Repeats mean failing or unstable hardware." + VendorHint(data),
        ("Microsoft-Windows-WER-SystemErrorReporting", 1001) or ("BugCheck", 1001) => "Blue screen (bug check). The text names the stop code.",
        ("Display", 4101) => "The graphics driver stopped responding and was reset (TDR). Often an unstable GPU, power or driver.",
        ("nvlddmkm", _) => "NVIDIA driver error. Repeats during games point at the GPU, its power cable or the driver.",
        ("disk", 7) or ("disk", 11) or ("disk", 51) or ("disk", 153) => "Disk I/O problem: check the drive and its cable/slot.",
        ("storahci", 129) or ("stornvme", 129) or ("storport", 129) or ("stornvme", 11) => "Storage controller reset: a drive stopped responding for a moment (can cause freezes).",
        ("volmgr", 161) => "Crash dump could not be written (often after a sudden power loss).",
        ("Microsoft-Windows-Kernel-Processor-Power", 37) => "The CPU was slowed by firmware (thermal or power limit).",
        ("Microsoft-Windows-Kernel-Boot", 29) or ("Microsoft-Windows-Kernel-Boot", 30) => null,
        _ => null,
    };

    static string VendorHint(IReadOnlyDictionary<string, string> data)
    {
        string? v = data.GetValueOrDefault("VendorID")?.ToLowerInvariant(), d = data.GetValueOrDefault("DeviceID");
        string? name = v switch
        {
            "0x10de" => "NVIDIA graphics card",
            "0x1d6a" => "Marvell/Aquantia AQtion network card",
            "0x1022" => "AMD chipset / CPU PCIe port",
            "0x144d" => "Samsung NVMe drive",
            "0x8086" => "Intel device",
            _ => null,
        };
        return name == null ? (v == null ? "" : $" Device: vendor {v} dev {d}.") : $" Device: {name} ({v}:{d}).";
    }

    public static string BackupDir => System.IO.Path.Combine(Settings.DataDir, "eventlog-backups");

    /// <summary>Saves the System and Application logs as .evtx (Event Viewer can open them), then empties them. Needs admin.</summary>
    public static List<string> ClearWithBackup()
    {
        System.IO.Directory.CreateDirectory(BackupDir);
        var saved = new List<string>();
        foreach (var log in new[] { "System", "Application" })
        {
            string path = System.IO.Path.Combine(BackupDir, $"{log}-{DateTime.Now:yyyyMMdd-HHmmss}.evtx");
            EventLogSession.GlobalSession.ClearLog(log, path); // writes the backup first, then clears
            saved.Add(path);
        }
        return saved;
    }

    /// <summary>Reads the last <paramref name="days"/> days, critical to informational, newest first (max <paramref name="max"/> per log).</summary>
    public static List<SysEvent> Read(int days, int max = 20000)
    {
        var list = new List<SysEvent>();
        long ms = (long)TimeSpan.FromDays(days).TotalMilliseconds;
        foreach (var log in new[] { "System", "Application" })
        {
            var q = new EventLogQuery(log, PathType.LogName,
                $"*[System[(Level=1 or Level=2 or Level=3 or Level=4 or Level=0) and TimeCreated[timediff(@SystemTime) <= {ms}]]]")
            { ReverseDirection = true };
            try
            {
                using var reader = new EventLogReader(q);
                int n = 0;
                for (var e = reader.ReadEvent(); e != null && n < max; e = reader.ReadEvent(), n++)
                    using (e) list.Add(Convert(log, e));
            }
            catch (EventLogException) { /* log not readable */ }
        }
        return list.OrderByDescending(e => e.Time).ToList();
    }

    static SysEvent Convert(string log, EventRecord e)
    {
        string source = e.ProviderName ?? "?";
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            // named EventData fields (BugcheckCode, VendorID, …) from the XML
            var x = System.Xml.Linq.XElement.Parse(e.ToXml());
            foreach (var d in x.Descendants().Where(d => d.Name.LocalName == "Data"))
                if (d.Attribute("Name")?.Value is { } k) data[k] = d.Value;
        }
        catch { }

        string msg;
        try { msg = e.FormatDescription() ?? ""; } catch { msg = ""; }
        if (msg.Length == 0) msg = data.Count > 0 ? string.Join(", ", data.Select(kv => $"{kv.Key}={kv.Value}")) : "(no description)";

        // source names in the log sometimes differ from the short names above
        string shortSource = source switch
        {
            "Microsoft-Windows-Kernel-Power" or "Microsoft-Windows-WHEA-Logger" or "Microsoft-Windows-WER-SystemErrorReporting"
                or "Microsoft-Windows-Kernel-Processor-Power" or "Microsoft-Windows-Kernel-Boot" => source,
            _ => source.Replace("Microsoft-Windows-", ""),
        };
        string? hint = KnownHint(source, e.Id, data) ?? KnownHint(shortSource, e.Id, data);

        int level = e.Level ?? 4;
        var sev = level switch { 1 => Severity.Bad, 2 => Severity.Bad, 3 => Severity.Warn, _ => Severity.Info };
        string levelText = level switch { 1 => "Critical", 2 => "Error", 3 => "Warning", _ => "Info" };
        if (hint != null && sev == Severity.Info) sev = Severity.Warn;

        return new SysEvent(e.TimeCreated ?? DateTime.MinValue, log, sev, levelText, e.Id, shortSource,
            msg.Replace("\r", "").Trim(), hint ?? "", hint != null);
    }
}
