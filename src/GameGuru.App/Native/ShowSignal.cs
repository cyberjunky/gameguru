using System.Runtime.InteropServices;

namespace GameGuru.App.Native;

/// <summary>
/// A named event that asks the running (administrator) GameGuru to show its window. A second start runs as the
/// normal user, and Windows does not let a normal process signal an elevated one by default: this event allows
/// "modify state" for everyone and carries a medium integrity label, so only showing the window can be asked.
/// </summary>
internal static partial class ShowSignal
{
    private const string Name = @"Local\GameGuru.ShowWindow";
    // Everyone: EVENT_MODIFY_STATE | SYNCHRONIZE. Medium integrity label, no write-up above it.
    private const string Sddl = "D:(A;;0x100002;;;WD)(A;;GA;;;BA)(A;;GA;;;SY)S:(ML;;NW;;;ME)";
    private const uint EventModifyState = 0x0002, Synchronize = 0x00100000;

    /// <summary>Asks a running instance to show its window. False when none is running.</summary>
    public static bool SignalRunning()
    {
        nint handle = OpenEvent(EventModifyState | Synchronize, false, Name);
        if (handle == 0) return false;
        try { return SetEvent(handle); }
        finally { CloseHandle(handle); }
    }

    /// <summary>Creates the event and calls <paramref name="show"/> (on a background thread) each time it is signalled.</summary>
    public static void Listen(Action show)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(Sddl, 1, out nint descriptor, out _)) return;
        nint handle;
        try
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), SecurityDescriptor = descriptor };
            handle = CreateEvent(ref attributes, false, false, Name);
        }
        finally { LocalFree(descriptor); }
        if (handle == 0) return;
        new Thread(() =>
        {
            while (WaitForSingleObject(handle, uint.MaxValue) == 0) show();
        }) { IsBackground = true, Name = "ShowSignal" }.Start();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public nint SecurityDescriptor;
        public int InheritHandle;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out nint descriptor, out uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateEventW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateEvent(ref SecurityAttributes attributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string name);

    [LibraryImport("kernel32.dll", EntryPoint = "OpenEventW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint OpenEvent(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, string name);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetEvent(nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
