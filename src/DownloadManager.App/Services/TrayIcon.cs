using System.Runtime.InteropServices;

namespace DownloadManager.App.Services;

/// <summary>
/// The icon in the notification area (system tray). The Windows App SDK has no tray API,
/// so this talks to Windows directly: a hidden message-only window receives the icon's
/// clicks, and a right-click shows a small menu. The same window is told when the clipboard
/// changes (for the "download links I copy" option). Events fire on the UI thread.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8000 + 1;             // WM_APP + 1
    private const string WindowClass = "DownloadManager.TrayIcon";

    private enum Command { Open = 1, ResumeAll, PauseAll, LimitSpeed, Exit }

    private readonly WndProc _wndProc;                          // kept in a field so it isn't garbage-collected
    private readonly IntPtr _window;
    private readonly IntPtr _icon;
    private readonly uint _taskbarCreatedMessage;
    private bool _disposed;

    public TrayIcon(string tooltip)
    {
        Tooltip = tooltip;
        _wndProc = WindowProc;
        var instance = GetModuleHandle(null);

        var windowClass = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = WindowClass,
        };
        RegisterClassEx(ref windowClass);
        _window = CreateWindowEx(0, WindowClass, "", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);

        // Our icon file (copied next to the .exe), or Windows' generic app icon as a fallback.
        var iconFile = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _icon = LoadImage(IntPtr.Zero, iconFile, 1 /* IMAGE_ICON */, GetSystemMetrics(49), GetSystemMetrics(50), 0x10 /* LR_LOADFROMFILE */);
        if (_icon == IntPtr.Zero) _icon = LoadIcon(IntPtr.Zero, (IntPtr)32512 /* IDI_APPLICATION */);

        // Explorer restarting (e.g. after a crash) removes every tray icon; this message says when to add ours back.
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        AddIcon();
        AddClipboardFormatListener(_window);
    }

    public string Tooltip { get; }

    public event Action? OpenRequested;
    public event Action? ResumeAllRequested;
    public event Action? PauseAllRequested;
    public event Action? ExitRequested;
    public event Action? SpeedLimitToggled;
    public event Action? ClipboardChanged;

    /// <summary>Whether the overall speed limit is on, to tick "Limit speed" in the menu.</summary>
    public Func<bool> IsSpeedLimited { get; set; } = () => false;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var data = NewData();
        Shell_NotifyIcon(NIM_DELETE, ref data);
        RemoveClipboardFormatListener(_window);
        DestroyWindow(_window);
        DestroyIcon(_icon);
    }

    private void AddIcon()
    {
        var data = NewData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.szTip = Tooltip;
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    private NOTIFYICONDATA NewData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window,
        uID = 1,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == CallbackMessage)
        {
            switch ((uint)lParam & 0xFFFF)
            {
                case WM_LBUTTONUP:
                    OpenRequested?.Invoke();
                    break;
                case WM_RBUTTONUP:
                    ShowMenu();
                    break;
            }
            return IntPtr.Zero;
        }
        if (message == WM_CLIPBOARDUPDATE)
        {
            ClipboardChanged?.Invoke();
            return IntPtr.Zero;
        }
        if (message == _taskbarCreatedMessage) AddIcon();
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, MF_STRING, (UIntPtr)Command.Open, "Open Download Manager");
        AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
        AppendMenu(menu, MF_STRING, (UIntPtr)Command.ResumeAll, "Resume all");
        AppendMenu(menu, MF_STRING, (UIntPtr)Command.PauseAll, "Pause all");
        AppendMenu(menu, MF_STRING | (IsSpeedLimited() ? MF_CHECKED : 0), (UIntPtr)Command.LimitSpeed, "Limit speed");
        AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
        AppendMenu(menu, MF_STRING, (UIntPtr)Command.Exit, "Exit");

        GetCursorPos(out var point);
        SetForegroundWindow(_window);                         // so the menu closes when you click elsewhere
        var chosen = (Command)TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, point.X, point.Y, _window, IntPtr.Zero);
        PostMessage(_window, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);

        switch (chosen)
        {
            case Command.Open: OpenRequested?.Invoke(); break;
            case Command.ResumeAll: ResumeAllRequested?.Invoke(); break;
            case Command.PauseAll: PauseAllRequested?.Invoke(); break;
            case Command.LimitSpeed: SpeedLimitToggled?.Invoke(); break;
            case Command.Exit: ExitRequested?.Invoke(); break;
        }
    }

    // --- Win32 ---------------------------------------------------------------------------

    private const uint NIM_ADD = 0, NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private const uint WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    private const uint MF_STRING = 0, MF_CHECKED = 0x8, MF_SEPARATOR = 0x800;
    private const uint WM_CLIPBOARDUPDATE = 0x031D;
    private const uint TPM_RIGHTBUTTON = 0x2, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private delegate IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? moduleName);
}
