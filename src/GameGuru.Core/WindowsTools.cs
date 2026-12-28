using System.ComponentModel;
using System.Diagnostics;

namespace GameGuru.Core;

/// <summary>
/// Starts Windows' own command-line tools. By full path, because GameGuru can run as administrator and must not start
/// whatever has the same name in a folder on the user's PATH.
/// </summary>
internal static class WindowsTools
{
    public static string PathOf(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    /// <summary>Runs a tool without a window. Returns -1 when it cannot be started.</summary>
    public static int Run(string exe, IEnumerable<string> args, out string output, int timeoutMs = 30000, IReadOnlyDictionary<string, string>? values = null)
    {
        output = "";
        try
        {
            var start = new ProcessStartInfo(PathOf(exe)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (string a in args) start.ArgumentList.Add(a);
            foreach (var (name, value) in values ?? new Dictionary<string, string>()) start.Environment[name] = value;
            using var p = Process.Start(start)!;
            output = p.StandardOutput.ReadToEnd();
            return p.WaitForExit(timeoutMs) ? p.ExitCode : -1;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return -1; }
    }

    /// <summary>
    /// Runs a fixed PowerShell command. Anything variable goes in <paramref name="values"/>, which the command reads as
    /// $env:NAME: a value is then never read as code, whatever quotes it contains.
    /// </summary>
    public static int PowerShell(string command, out string output, params (string Name, string Value)[] values)
    {
        var environment = values.ToDictionary(v => v.Name, v => v.Value);
        // Only Windows' own modules: the user's module folders must not run as administrator.
        environment["PSModulePath"] = PathOf(@"WindowsPowerShell\v1.0\Modules");
        return Run(@"WindowsPowerShell\v1.0\powershell.exe",
            ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes("$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [Text.Encoding]::UTF8; " + command))],
            out output, values: environment);
    }
}
