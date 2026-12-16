using System.Runtime.InteropServices;
using System.Text;

namespace GameGuru.Core;

/// <summary>
/// NVIDIA driver settings (the same store the NVIDIA Control Panel and NVIDIA Profile Inspector use),
/// through NVAPI's DRS functions in nvapi64.dll, which ships with the driver.
/// </summary>
public sealed class NvDrs : IDisposable
{
    // ---- NVAPI plumbing -------------------------------------------------------------------
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int D0();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DOut(out IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DH(IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DHOut(IntPtr h, out IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DFindApp(IntPtr s, [MarshalAs(UnmanagedType.LPWStr)] string app, out IntPtr p, IntPtr appInfo);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DGetSetting(IntPtr s, IntPtr p, uint id, IntPtr setting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DSetSetting(IntPtr s, IntPtr p, IntPtr setting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DDelSetting(IntPtr s, IntPtr p, uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DEnumIds(IntPtr ids, ref uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DNameFromId(uint id, IntPtr name);

    static T Fn<T>(uint id) where T : Delegate
    {
        var p = QueryInterface(id);
        if (p == IntPtr.Zero) throw new InvalidOperationException($"NVAPI function 0x{id:X8} not available");
        return Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    static void Check(int status, string what)
    {
        if (status != 0) throw new InvalidOperationException($"NVAPI {what} failed ({status})");
    }

    // NVDRS_SETTING_V1 layout (bytes)
    const int SettingSize = 12320;
    const uint SettingVersion = SettingSize | (1u << 16);
    const int OffName = 4, OffId = 4100, OffType = 4104, OffLocation = 4108, OffCurrentIsPredefined = 4112, OffCurrent = 8220;
    // NVDRS_APPLICATION_V3
    const int AppSize = 20488;
    const uint AppVersion = AppSize | (3u << 16);

    public const int StatusSettingNotFound = -160; // NVAPI_SETTING_NOT_FOUND

    readonly IntPtr _session;

    public NvDrs()
    {
        Check(Fn<D0>(0x0150E828)(), "Initialize");
        Check(Fn<DOut>(0x0694D52E)(out _session), "CreateSession");
        Check(Fn<DH>(0x375DBD6B)(_session), "LoadSettings");
    }

    public IntPtr BaseProfile()
    {
        Check(Fn<DHOut>(0xDA8466A0)(_session, out var p), "GetBaseProfile");
        return p;
    }

    /// <summary>The driver profile that applies to an exe (e.g. bf6.exe), or Zero.</summary>
    public int LastFindStatus { get; private set; }

    public IntPtr ProfileForApp(string exe)
    {
        // NVDRS_APPLICATION V4/V3/V2/V1 sizes: try newest first
        foreach (var (size, ver) in new[] { (AppSize, 4u), (AppSize, 3u), (16392, 2u), (12296, 1u) })
        {
            var app = Marshal.AllocHGlobal(AppSize);
            try
            {
                unsafe { new Span<byte>((void*)app, AppSize).Clear(); }
                Marshal.WriteInt32(app, (int)((uint)size | (ver << 16)));
                LastFindStatus = Fn<DFindApp>(0xEEE566B2)(_session, exe, out var p, app);
                if (LastFindStatus == 0) return p;
                if (LastFindStatus != -9) break; // -9 = NVAPI_INCOMPATIBLE_STRUCT_VERSION: try older layout
            }
            finally { Marshal.FreeHGlobal(app); }
        }
        return IntPtr.Zero;
    }

    public sealed record Value(uint Id, string Name, uint Current, bool IsPredefined, int Location);

    /// <summary>Reads a DWORD setting; null when it is not set on this profile.</summary>
    public Value? Get(IntPtr profile, uint id)
    {
        var buf = Marshal.AllocHGlobal(SettingSize);
        try
        {
            unsafe { new Span<byte>((void*)buf, SettingSize).Clear(); }
            Marshal.WriteInt32(buf, (int)SettingVersion);
            int st = Fn<DGetSetting>(0x73BF8338)(_session, profile, id, buf);
            if (st == StatusSettingNotFound) return null;
            Check(st, $"GetSetting 0x{id:X8}");
            if (Marshal.ReadInt32(buf, OffType) != 0) return null; // only DWORD settings
            string name = Marshal.PtrToStringUni(buf + OffName) ?? "";
            return new Value(id, name, (uint)Marshal.ReadInt32(buf, OffCurrent),
                Marshal.ReadInt32(buf, OffCurrentIsPredefined) != 0, Marshal.ReadInt32(buf, OffLocation));
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public void Set(IntPtr profile, uint id, uint value)
    {
        var buf = Marshal.AllocHGlobal(SettingSize);
        try
        {
            unsafe { new Span<byte>((void*)buf, SettingSize).Clear(); }
            Marshal.WriteInt32(buf, (int)SettingVersion);
            Marshal.WriteInt32(buf, OffId, (int)id);
            Marshal.WriteInt32(buf, OffType, 0); // NVDRS_DWORD_TYPE
            Marshal.WriteInt32(buf, OffCurrent, (int)value);
            Check(Fn<DSetSetting>(0x577DD202)(_session, profile, buf), $"SetSetting 0x{id:X8}");
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Removes a user value so the driver default applies again.</summary>
    public void Reset(IntPtr profile, uint id)
    {
        int st = Fn<DDelSetting>(0xE4A26362)(_session, profile, id);
        if (st != StatusSettingNotFound) Check(st, $"DeleteProfileSetting 0x{id:X8}");
    }

    public void Save() => Check(Fn<DH>(0xFCBC7E14)(_session), "SaveSettings");

    public static string NameOf(uint id)
    {
        var buf = Marshal.AllocHGlobal(4096);
        try
        {
            unsafe { new Span<byte>((void*)buf, 4096).Clear(); }
            return Fn<DNameFromId>(0xD61CBE6E)(id, buf) == 0 ? Marshal.PtrToStringUni(buf) ?? "" : "";
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static List<uint> AllSettingIds()
    {
        uint count = 4096;
        var buf = Marshal.AllocHGlobal((int)count * 4);
        try
        {
            Check(Fn<DEnumIds>(0xF020614A)(buf, ref count), "EnumAvailableSettingIds");
            var ids = new List<uint>((int)count);
            for (int i = 0; i < count; i++) ids.Add((uint)Marshal.ReadInt32(buf, i * 4));
            return ids;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Diagnostic dump: every DWORD setting with a value on the global and the game profile.</summary>
    public static string Dump(string gameExe)
    {
        var sb = new StringBuilder();
        using var drs = new NvDrs();
        var ids = AllSettingIds();
        sb.AppendLine($"available settings: {ids.Count}");
        var baseP = drs.BaseProfile();
        var gameP = drs.ProfileForApp(gameExe);
        sb.AppendLine($"game profile for {gameExe}: {(gameP == IntPtr.Zero ? "none" : "found")} (status {drs.LastFindStatus})");
        foreach (var id in ids)
        {
            string name = NameOf(id);
            var b = drs.Get(baseP, id);
            var g = gameP != IntPtr.Zero ? drs.Get(gameP, id) : null;
            sb.AppendLine($"0x{id:X8}\t{name}\tglobal={(b == null ? "-" : $"0x{b.Current:X} ({(b.IsPredefined ? "default" : "user")})")}" +
                          $"\tgame={(g == null ? "-" : $"0x{g.Current:X} ({(g.IsPredefined ? "default" : "user")}, loc {g.Location})")}");
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        try { Fn<DH>(0xDAD9CFF8)(_session); } catch { }
    }
}
