using System.Security.Principal;
using GameGuru.Core.Config;
using GameGuru.Core.Updates;

namespace GameGuru.Core;

/// <summary>
/// Where GameGuru keeps its data. As administrator that is a folder in %ProgramData% that only administrators can
/// change, because GameGuru acts on its settings with administrator rights. In limited mode it is %LocalAppData%\GameGuru.
/// </summary>
internal static class DataFolder
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string LimitedFolder = Path.Combine(Local, "GameGuru");

    /// <summary>What happened while the folder was chosen, for the activity log.</summary>
    public static List<string> Notes { get; } = [];

    public static bool IsAdmin { get; } = CheckAdmin();

    private static bool CheckAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static string Choose()
    {
        if (!IsAdmin) return LimitedFolder;
        try
        {
            if (ProtectedFolder.ProtectUserFolder())
                // "GamerGuru": the name until 2026-12-08
                foreach (string old in new[] { LimitedFolder, Path.Combine(Local, "GamerGuru") })
                    if (File.Exists(Path.Combine(old, "settings.json")))
                    {
                        Import(old, ProtectedFolder.UserFolder, Notes);
                        break;
                    }
            return ProtectedFolder.UserFolder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never fall back to a folder that others can write to: use a new one, with default settings.
            string other = $"{ProtectedFolder.AdministratorFolder}-{Guid.NewGuid():N}";
            ProtectedFolder.Protect(other, ProtectedFolder.CurrentUser());
            Notes.Add($"[--] {ex.Message} Default settings are used this time, from {other}.");
            return other;
        }
    }

    /// <summary>
    /// Takes over the data of version 0.1.0, once. Any program could change those files, so they are read as data and
    /// checked, never copied, and whatever would give GameGuru something new to do as administrator is left out.
    /// </summary>
    internal static void Import(string from, string to, List<string> notes)
    {
        var (settings, leftOut) = Settings.Import(ReadText(Path.Combine(from, "settings.json")));
        settings.SaveTo(to);
        notes.Add($"[ok] your settings are now in {to}, where only administrators can change them");
        if (leftOut.Count > 0)
            notes.Add($"[--] not taken over, check them and add them again if they are yours: {string.Join(", ", leftOut)}");

        if (OptState.Parse(ReadText(Path.Combine(from, "gaming-mode-state.json"))) is { Active: true } state)
        {
            state.StoppedServices.RemoveAll(name => !Optimizer.MatchesService(settings, name));
            state.SaveTo(to);
        }
        NvTweaks.Import(from, to);
        UpdateState.Load(from).Save(to);
        new DonatePrompt(Path.Combine(from, "donate.json")).CopyTo(Path.Combine(to, "donate.json"));
        if (Directory.Exists(Path.Combine(from, "sessions"))) notes.Add($"[ok] your earlier recordings are still in {Path.Combine(from, "sessions")}");
    }

    private static string ReadText(string file)
    {
        try { return File.ReadAllText(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}
