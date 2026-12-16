using System.Runtime.InteropServices;
using static GameGuru.App.Native.Shell32;
using static GameGuru.App.Native.User32;

namespace GameGuru.App.Services;

/// <summary>
/// Notification-area icon (Shell_NotifyIcon, version 4) on a message-only window owned by the UI thread.
/// Left click opens the window; right click shows gaming mode on / restore and Exit.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WM_APP + 1;
    private const int CmdOpen = 1, CmdExit = 2, CmdGamingOn = 3, CmdRestore = 4;

    private static readonly Dictionary<nint, TrayIcon> Instances = [];

    private readonly string _className = "GameGuruTrayWindow_" + Environment.ProcessId;
    private readonly nint _hwnd;
    private readonly uint _taskbarCreated, _exit;
    private readonly nint _icon;
    private readonly Guid _id = new("6B2E4D71-9C3A-4F58-A1D6-2E7F0B9C5A84");
    private string _tooltip = "GameGuru";
    private bool _added;

    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action? GamingModeRequested;
    public event Action? RestoreRequested;

    /// <summary>True while gaming mode is on: the menu shows a check mark.</summary>
    public Func<bool>? GamingModeOn { get; set; }

    public TrayIcon(string iconFile)
    {
        nint instance = GetModuleHandle(null);
        fixed (char* cls = _className)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &StaticWndProc,
                hInstance = instance,
                lpszClassName = cls,
            };
            RegisterClassEx(wc);
        }
        _hwnd = CreateWindowEx(0, _className, "", 0, 0, 0, 0, 0, HWND_MESSAGE, 0, instance, 0);
        Instances[_hwnd] = this;
        int size = GetSystemMetrics(SM_CXSMICON);
        _icon = LoadImage(0, iconFile, IMAGE_ICON, size, size, LR_LOADFROMFILE);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _exit = RegisterWindowMessage("GameGuruExit");   // sent by Setup before it installs an update
        Add();
    }

    public void Update(string tooltip)
    {
        tooltip = tooltip.Length > 120 ? tooltip[..120] : tooltip;
        if (tooltip == _tooltip) return;
        _tooltip = tooltip;
        if (_added) Shell_NotifyIcon(NIM_MODIFY, Data());
    }

    private void Add()
    {
        _added = Shell_NotifyIcon(NIM_ADD, Data());
        if (!_added)
        {
            // A stale icon with our GUID (e.g. after a crash) blocks NIM_ADD: remove it and retry.
            Shell_NotifyIcon(NIM_DELETE, Data());
            _added = Shell_NotifyIcon(NIM_ADD, Data());
        }
        if (_added)
        {
            var data = Data();
            data.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, data);
        }
    }

    private NOTIFYICONDATAW Data()
    {
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _hwnd,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_GUID | NIF_SHOWTIP,
            uCallbackMessage = CallbackMessage,
            hIcon = _icon,
            guidItem = _id,
        };
        data.SetTip(_tooltip);
        return data;
    }

    [UnmanagedCallersOnly]
    private static nint StaticWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (Instances.TryGetValue(hwnd, out var tray)) return tray.WndProc(hwnd, msg, wParam, lParam);
        }
        catch (Exception) { /* never let an exception cross the native boundary */ }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == CallbackMessage)
        {
            switch ((uint)(lParam & 0xFFFF))
            {
                case NIN_SELECT or NIN_KEYSELECT:   // a click also sends WM_LBUTTONUP: handling both would open the window twice
                    OpenRequested?.Invoke();
                    break;
                case WM_CONTEXTMENU or WM_RBUTTONUP:
                    ShowMenu();
                    break;
            }
            return 0;
        }
        if (msg == _exit && _exit != 0)
        {
            ExitRequested?.Invoke();
            return 0;
        }
        if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            _added = false;   // Explorer restarted: add the icon again
            Add();
            return 0;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        nint menu = CreatePopupMenu();
        try
        {
            bool on = GamingModeOn?.Invoke() == true;
            AppendMenu(menu, MF_STRING | MF_DEFAULT, CmdOpen, "&Open GameGuru");
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING | (on ? MF_CHECKED : 0), CmdGamingOn, "&Gaming mode on");
            AppendMenu(menu, MF_STRING | (on ? 0 : MF_GRAYED), CmdRestore, "&Restore normal");
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING, CmdExit, "E&xit");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);   // so the menu closes when clicking elsewhere
            int cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, _hwnd, 0);
            PostMessage(_hwnd, WM_NULL, 0, 0);

            switch (cmd)
            {
                case CmdOpen: OpenRequested?.Invoke(); break;
                case CmdExit: ExitRequested?.Invoke(); break;
                case CmdGamingOn: GamingModeRequested?.Invoke(); break;
                case CmdRestore: RestoreRequested?.Invoke(); break;
            }
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (_added) Shell_NotifyIcon(NIM_DELETE, Data());
        _added = false;
        Instances.Remove(_hwnd);
        DestroyWindow(_hwnd);
        UnregisterClass(_className, GetModuleHandle(null));
        if (_icon != 0) DestroyIcon(_icon);
    }
}
