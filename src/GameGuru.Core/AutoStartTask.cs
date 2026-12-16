using System.Diagnostics;
using System.Text.RegularExpressions;

namespace GameGuru.Core;

/// <summary>
/// Starts GameGuru at logon, elevated and minimized to the tray, via Task Scheduler
/// (an elevated Run-key entry would show a UAC prompt at every logon).
/// </summary>
public static partial class AutoStartTask
{
    const string Name = "GameGuru";
    const string LegacyName = "GamerGuru";

    /// <summary>
    /// The program the task starts. The installed app passes its app execution alias
    /// (%LocalAppData%\Microsoft\WindowsApps\GameGuru.exe): the package folder changes with every update.
    /// </summary>
    public static string LaunchPath { get; set; } = Environment.ProcessPath!;

    public static bool IsEnabled() => Run("schtasks.exe", $"/Query /TN {Name}", out _) == 0;

    /// <summary>The program the task starts now, or null when there is no task.</summary>
    public static string? CurrentTarget()
    {
        if (Run("schtasks.exe", $"/Query /TN {Name} /XML", out string xml) != 0) return null;
        var m = CommandElement().Match(xml);
        return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim().Trim('"')) : null;
    }

    /// <summary>
    /// Points an existing task at <see cref="LaunchPath"/> again, after GameGuru moved (old GamerGuru task, a
    /// development build that became the installed app). Returns true when it changed something. Needs admin.
    /// </summary>
    public static bool Refresh()
    {
        bool legacy = Run("schtasks.exe", $"/Query /TN {LegacyName}", out _) == 0;
        if (legacy) Run("schtasks.exe", $"/Delete /TN {LegacyName} /F", out _);
        string? target = CurrentTarget();
        if (!legacy && (target is null || string.Equals(target, LaunchPath, StringComparison.OrdinalIgnoreCase))) return false;
        return Enable();
    }

    public static bool Enable()
    {
        string exe = LaunchPath.Replace("'", "''");
        // no 3-day run limit, keep running on battery
        string ps =
            $"$a = New-ScheduledTaskAction -Execute '{exe}' -Argument '--minimized'; " +
            "$t = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME; " +
            "$s = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries; " +
            "$p = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Highest; " +
            $"Register-ScheduledTask -TaskName {Name} -Action $a -Trigger $t -Settings $s -Principal $p -Force | Out-Null";
        string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        Run(powershell, $"-NoProfile -NonInteractive -Command \"{ps}\"", out _);
        return IsEnabled();
    }

    public static bool Disable()
    {
        Run("schtasks.exe", $"/Delete /TN {Name} /F", out _);
        return !IsEnabled();
    }

    static int Run(string exe, string args, out string output)
    {
        output = "";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30000);
            return p.ExitCode;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return -1; }
    }

    [GeneratedRegex(@"<Command>(.*?)</Command>", RegexOptions.Singleline)]
    private static partial Regex CommandElement();
}
