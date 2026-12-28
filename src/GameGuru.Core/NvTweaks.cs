using System.IO;
using System.Text.Json;

namespace GameGuru.Core;

/// <summary>
/// The few NVIDIA driver settings worth changing for BF6, written to the bf6.exe driver profile
/// (not globally). Old values are stored so Restore puts them back exactly.
/// </summary>
public static class NvTweaks
{
    public sealed record Tweak(uint Id, string Label, string Why, uint Value, string ValueLabel, bool Global = false);

    public const uint ShaderCacheSize = 0x00AC8497;   // Shader disk cache maximum size
    public const uint PowerMode = 0x1057EB71;         // Power management mode

    public static readonly Tweak[] Tweaks =
    [
        new(ShaderCacheSize, "Shader cache size", "Unlimited: BF6 does not recompile shaders every match.", 0xFFFFFFFF, "Unlimited", Global: true),
        new(PowerMode, "Power management mode", "Prefer maximum performance while BF6 runs: no clock dips between scenes.", 1, "Prefer maximum performance"),
    ];

    const string FileName = "nvidia-state.json";
    sealed class Saved { public Dictionary<string, uint?> Old { get; set; } = []; }
    static string StatePath => Path.Combine(Settings.StateDir, FileName);

    public sealed record Status(Tweak Tweak, string Current, bool IsSet);

    public static List<Status> Read(string gameExe)
    {
        using var drs = new NvDrs();
        var game = drs.ProfileForApp(gameExe);
        var global = drs.BaseProfile();
        var list = new List<Status>();
        foreach (var t in Tweaks)
        {
            var v = drs.Get(t.Global || game == IntPtr.Zero ? global : game, t.Id)
                    ?? (t.Global ? null : drs.Get(global, t.Id));
            string cur = v == null ? "Driver default" : v.Current == t.Value ? t.ValueLabel : $"0x{v.Current:X}";
            list.Add(new(t, cur, v?.Current == t.Value));
        }
        return list;
    }

    public static void Apply(string gameExe)
    {
        using var drs = new NvDrs();
        var game = drs.ProfileForApp(gameExe);
        var global = drs.BaseProfile();
        var saved = File.Exists(StatePath) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(StatePath)) ?? new() : new Saved();
        foreach (var t in Tweaks)
        {
            var profile = t.Global || game == IntPtr.Zero ? global : game;
            string key = (profile == global ? "global:" : "game:") + t.Id.ToString("X8");
            var cur = drs.Get(profile, t.Id);
            if (!saved.Old.ContainsKey(key))
                saved.Old[key] = cur is { IsPredefined: false } ? cur.Current : null; // null = was driver default
            drs.Set(profile, t.Id, t.Value);
        }
        drs.Save();
        Directory.CreateDirectory(Settings.StateDir);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(saved));
    }

    public static void Restore(string gameExe)
    {
        if (!File.Exists(StatePath)) return;
        var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(StatePath)) ?? new();
        using var drs = new NvDrs();
        var game = drs.ProfileForApp(gameExe);
        var global = drs.BaseProfile();
        foreach (var (key, old) in saved.Old)
        {
            var profile = key.StartsWith("global:") ? global : game;
            if (profile == IntPtr.Zero) continue;
            // Only what Apply changes, whatever the file says.
            if (Tweaks.FirstOrDefault(t => key.EndsWith(":" + t.Id.ToString("X8"), StringComparison.Ordinal)) is not { Id: var id }) continue;
            if (old is uint v) drs.Set(profile, id, v);
            else drs.Reset(profile, id);
        }
        drs.Save();
        File.Delete(StatePath);
    }

    /// <summary>Takes over the old values that version 0.1.0 saved; see <see cref="DataFolder"/>.</summary>
    internal static void Import(string from, string to)
    {
        try
        {
            string old = Path.Combine(from, FileName);
            if (File.Exists(old) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(old)) is { Old: not null } saved)
                File.WriteAllText(Path.Combine(to, FileName), JsonSerializer.Serialize(saved));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public static bool HasRestore => File.Exists(StatePath);
}
