using System.Globalization;
using System.IO;

namespace GameGuru.Core;

public enum Bf6Kind { Level, Toggle, Reflex, Number }

/// <summary>Which preset to fill in on the BF6 page.</summary>
public enum Bf6Preset
{
    /// <summary>CPU-light: lower only CPU-heavy settings, leave GPU settings as they are.</summary>
    Smooth,
    /// <summary>Smooth + use the RTX 5080's headroom for image quality and turn off the image-smearing effects.</summary>
    BestExperience,
}

/// <summary>One BF6 setting the optimizer knows about.</summary>
public sealed class Bf6Setting
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Impact { get; init; }   // what it costs: CPU / GPU / VRAM
    public required Bf6Kind Kind { get; init; }
    public required string Group { get; init; }
    public bool CpuHeavy { get; init; }

    public string? Current { get; set; }            // raw value in the file, null = not present
    public string Target { get; set; } = "";        // raw value to write
    public string Recommended { get; set; } = "";   // for the preset chosen on the page

    public static readonly string[] Levels = ["Low", "Medium", "High", "Ultra", "Overkill"];

    public string[] Options => Kind switch
    {
        Bf6Kind.Level => Levels,
        Bf6Kind.Toggle => ["Off", "On"],
        Bf6Kind.Reflex => ["Off", "On", "On + Boost"],
        _ => [],
    };

    /// <summary>Raw file value → option index (toggles stored as floats, e.g. motion blur 0.35, count as On).</summary>
    public int Index(string? raw)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return -1;
        if (Kind == Bf6Kind.Toggle) return v > 0 ? 1 : 0;
        return (int)Math.Round(v);
    }

    /// <summary>Raw file value → label (e.g. "2" → "High").</summary>
    public string Display(string? raw)
    {
        if (raw == null) return "–";
        if (Kind == Bf6Kind.Number)
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString("0", CultureInfo.InvariantCulture) : raw;
        int i = Index(raw);
        if (Kind == Bf6Kind.Toggle && i == 1 && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f is > 0 and < 1)
            return $"On ({f * 100:0}%)";
        return i >= 0 && i < Options.Length ? Options[i] : raw;
    }

    /// <summary>True when the file already has the recommended value (1.000000 equals 1).</summary>
    public bool MatchesRecommended => Kind == Bf6Kind.Number
        ? double.TryParse(Current, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
          && double.TryParse(Recommended, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && Math.Abs(a - b) < 0.01
        : Current != null && Index(Current) == Index(Recommended);
}

/// <summary>Reads and writes Battlefield 6's settings file (Documents\Battlefield 6\settings\…\PROFSAVEbf6mp_profile).</summary>
public sealed class Bf6Config
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const string GroupCpu = "CPU-heavy: these decide how hard the processor works per frame";
    public const string GroupGpu = "GPU and VRAM: cheap while the RTX 5080 has headroom";
    public const string GroupSmooth = "Smoothness and latency";
    public const string GroupClarity = "Image clarity: effects that smear or blur what you aim at";
    public const string GroupInput = "Input";

    public string? FilePath { get; }
    public Bf6Preset Preset { get; }
    public List<Bf6Setting> Settings { get; } =
    [
        new() { Group = GroupCpu, Key = "GstRender.MeshQuality", Label = "Mesh quality", Impact = "CPU: object detail and draw distance", Kind = Bf6Kind.Level, CpuHeavy = true },
        new() { Group = GroupCpu, Key = "GstRender.TerrainQuality", Label = "Terrain quality", Impact = "CPU: terrain detail", Kind = Bf6Kind.Level, CpuHeavy = true },
        new() { Group = GroupCpu, Key = "GstRender.UndergrowthQuality", Label = "Undergrowth", Impact = "CPU: grass and bushes (lower also hides less of the enemy)", Kind = Bf6Kind.Level, CpuHeavy = true },
        new() { Group = GroupCpu, Key = "GstRender.EffectsQuality", Label = "Effects", Impact = "CPU + GPU: explosions, smoke, destruction", Kind = Bf6Kind.Level, CpuHeavy = true },
        new() { Group = GroupCpu, Key = "GstRender.SunShadowQuality", Label = "Sun shadows", Impact = "CPU: shadow draw calls", Kind = Bf6Kind.Level, CpuHeavy = true },
        new() { Group = GroupCpu, Key = "GstRender.LocalLightShadowQuality", Label = "Local light shadows", Impact = "CPU: shadow draw calls", Kind = Bf6Kind.Level, CpuHeavy = true },
        new() { Group = GroupCpu, Key = "GstRender.ShadowQuality", Label = "Shadow quality", Impact = "CPU + GPU", Kind = Bf6Kind.Level, CpuHeavy = true },

        new() { Group = GroupGpu, Key = "GstRender.TextureQuality", Label = "Texture quality", Impact = "VRAM: Ultra fits in 16 GB at 3440×1440", Kind = Bf6Kind.Level },
        new() { Group = GroupGpu, Key = "GstRender.TextureFiltering", Label = "Texture filtering", Impact = "GPU (almost free): sharper ground at an angle", Kind = Bf6Kind.Level },
        new() { Group = GroupGpu, Key = "GstRender.LightingQuality", Label = "Lighting", Impact = "GPU", Kind = Bf6Kind.Level },
        new() { Group = GroupGpu, Key = "GstRender.VolumetricQuality", Label = "Volumetrics", Impact = "GPU: fog, smoke and light shafts", Kind = Bf6Kind.Level },
        new() { Group = GroupGpu, Key = "GstRender.ReflectionQuality", Label = "Reflections", Impact = "GPU", Kind = Bf6Kind.Level },
        new() { Group = GroupGpu, Key = "GstRender.AmbientOcclusion", Label = "Ambient occlusion", Impact = "GPU: contact shadows, depth", Kind = Bf6Kind.Level },
        new() { Group = GroupGpu, Key = "GstRender.PostProcessQuality", Label = "Post-processing", Impact = "GPU", Kind = Bf6Kind.Level },

        new() { Group = GroupSmooth, Key = "GstRender.FutureFrameRendering", Label = "Future frame rendering", Impact = "Smoother when the CPU is the limit (+~1 frame latency)", Kind = Bf6Kind.Toggle },
        new() { Group = GroupSmooth, Key = "GstRender.NvidiaLowLatency", Label = "NVIDIA Reflex", Impact = "Lower input latency", Kind = Bf6Kind.Reflex },
        new() { Group = GroupSmooth, Key = "GstRender.FrameRateLimiterEnable", Label = "Frame rate limit", Impact = "Caps CPU work; steadier frame times", Kind = Bf6Kind.Toggle },
        new() { Group = GroupSmooth, Key = "GstRender.FrameRateLimit", Label = "Frame rate limit (fps)", Impact = "Refresh rate minus 3 keeps G-SYNC active", Kind = Bf6Kind.Number },
        new() { Group = GroupSmooth, Key = "GstRender.NVIDIADynamicFrameGenerationEnabled", Label = "Dynamic frame generation", Impact = "Off: caused the round-2 stutter on this PC (bursts of fake frames)", Kind = Bf6Kind.Toggle },
        new() { Group = GroupSmooth, Key = "GstRender.NVIDIAFrameGenerationEnabled", Label = "Frame generation", Impact = "Off: adds latency; not needed below the refresh rate", Kind = Bf6Kind.Toggle },
        new() { Group = GroupSmooth, Key = "GstRender.DRSEnabled", Label = "Dynamic resolution", Impact = "Off: the image would go soft whenever the CPU is busy", Kind = Bf6Kind.Toggle },

        new() { Group = GroupClarity, Key = "GstRender.MotionBlurWorld", Label = "Motion blur (world)", Impact = "Blurs targets while you turn", Kind = Bf6Kind.Toggle },
        new() { Group = GroupClarity, Key = "GstRender.MotionBlurWeapon", Label = "Motion blur (weapon)", Impact = "Blurs your own weapon", Kind = Bf6Kind.Toggle },
        new() { Group = GroupClarity, Key = "GstRender.WeaponDOF", Label = "Weapon depth of field", Impact = "Blurs the edges when aiming", Kind = Bf6Kind.Toggle },
        new() { Group = GroupClarity, Key = "GstRender.ChromaticAberration", Label = "Chromatic aberration", Impact = "Colour fringes at the screen edges", Kind = Bf6Kind.Toggle },
        new() { Group = GroupClarity, Key = "GstRender.FilmGrain", Label = "Film grain", Impact = "Noise over the image", Kind = Bf6Kind.Toggle },
        new() { Group = GroupClarity, Key = "GstRender.Vignette", Label = "Vignette", Impact = "Darkens the corners (wide on 21:9)", Kind = Bf6Kind.Toggle },
        new() { Group = GroupClarity, Key = "GstRender.LensDistortion", Label = "Lens distortion", Impact = "Bends the image edges", Kind = Bf6Kind.Toggle },

        new() { Group = GroupInput, Key = "GstInput.MouseRawInput", Label = "Raw mouse input", Impact = "No Windows mouse acceleration", Kind = Bf6Kind.Toggle },
    ];

    public double RefreshHz { get; private set; } = double.NaN;

    public static string? Locate()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Battlefield 6", "settings");
        if (!Directory.Exists(root)) return null;
        return Directory.EnumerateFiles(root, "PROFSAVEbf6mp_profile", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "BACKUP" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    public Bf6Config(Bf6Preset preset = Bf6Preset.Smooth)
    {
        Preset = preset;
        FilePath = Locate();
        if (FilePath == null) return;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(FilePath))
        {
            int sp = line.IndexOf(' ');
            if (sp > 0) values[line[..sp]] = line[(sp + 1)..].Trim();
        }
        if (values.TryGetValue("GstRender.FullscreenRefreshRate", out var hz) && double.TryParse(hz, NumberStyles.Float, Inv, out var h))
            RefreshHz = h;

        foreach (var s in Settings)
        {
            s.Current = values.GetValueOrDefault(s.Key);
            s.Recommended = Recommend(s);
            s.Target = s.Current ?? s.Recommended;
        }
    }

    /// <summary>
    /// This PC: Threadripper PRO 3945WX (Zen 2) is the limit in 64-player BF6, the RTX 5080 ran at 20–40 %
    /// at the 97 fps cap. So: CPU-heavy settings at Medium at most, frame generation off, and in
    /// Best experience the GPU's spare capacity goes into image quality (frame cap unchanged).
    /// </summary>
    string Recommend(Bf6Setting s)
    {
        int Lvl(string? v) => (int)Math.Round(double.TryParse(v, NumberStyles.Float, Inv, out var d) ? d : 2);
        bool best = Preset == Bf6Preset.BestExperience;
        return s.Key switch
        {
            _ when s.CpuHeavy => Math.Min(Lvl(s.Current), 1).ToString(Inv),      // Medium at most
            "GstRender.FutureFrameRendering" => "1",
            "GstRender.NvidiaLowLatency" => "1",
            "GstRender.FrameRateLimiterEnable" => "1",
            "GstRender.FrameRateLimit" => (double.IsNaN(RefreshHz) ? 97 : Math.Round(RefreshHz) - 3).ToString("0.000000", Inv),
            "GstRender.NVIDIADynamicFrameGenerationEnabled" or "GstRender.NVIDIAFrameGenerationEnabled" or "GstRender.DRSEnabled" => "0",
            "GstInput.MouseRawInput" => "1",
            _ when s.Group == GroupClarity => best ? "0" : s.Current ?? "0",
            "GstRender.TextureFiltering" when best => "4",                          // Overkill: almost free
            _ when s.Group == GroupGpu && best => Math.Max(Lvl(s.Current), 3).ToString(Inv), // Ultra at least
            _ => s.Current ?? "2",                                                  // GPU settings: keep
        };
    }

    public static bool GameRunning(string exe)
    {
        var ps = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }

    /// <summary>The first original; ".gamerguru-original" was written by the build from before the rename.</summary>
    string BackupPath
    {
        get
        {
            string now = FilePath + ".gameguru-original", legacy = FilePath + ".gamerguru-original";
            return !File.Exists(now) && File.Exists(legacy) ? legacy : now;
        }
    }

    public bool HasBackup => FilePath != null && File.Exists(BackupPath);

    /// <summary>Writes the Target values. Keeps the very first original as a backup.</summary>
    public int Apply()
    {
        if (FilePath == null) throw new FileNotFoundException("BF6 settings file not found");
        if (!File.Exists(BackupPath)) File.Copy(FilePath, BackupPath);
        File.Copy(FilePath, FilePath + $".gameguru-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);

        var lines = File.ReadAllLines(FilePath).ToList();
        int changed = 0;
        foreach (var s in Settings.Where(s => s.Target.Length > 0 && s.Target != s.Current))
        {
            // toggles stored as floats: "0" vs "0.000000" is not a change
            if (s.Kind != Bf6Kind.Number && s.Current != null && s.Index(s.Target) == s.Index(s.Current)) continue;
            string value = s.Kind == Bf6Kind.Number || s.Current?.Contains('.') == true
                ? double.Parse(s.Target, Inv).ToString("0.000000", Inv)
                : s.Target;
            int i = lines.FindIndex(l => l.StartsWith(s.Key + " ", StringComparison.Ordinal));
            if (i >= 0) lines[i] = s.Key + " " + value;
            else lines.Add(s.Key + " " + value);
            s.Current = value;
            changed++;
        }
        // tell the game the preset is custom so it does not override the individual values
        int o = lines.FindIndex(l => l.StartsWith("GstRender.OverallGraphicsQuality ", StringComparison.Ordinal));
        if (changed > 0 && o >= 0) lines[o] = "GstRender.OverallGraphicsQuality 6";
        File.WriteAllLines(FilePath, lines);
        return changed;
    }

    /// <summary>Puts back the file as it was before GameGuru first changed it.</summary>
    public void RestoreOriginal()
    {
        if (FilePath == null || !File.Exists(BackupPath)) throw new FileNotFoundException("No GameGuru backup found");
        File.Copy(BackupPath, FilePath, overwrite: true);
    }
}
