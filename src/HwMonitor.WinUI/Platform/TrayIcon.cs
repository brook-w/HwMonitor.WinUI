using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace HwMonitor;

// Hide the window only once Explorer has accepted our notification icon.
internal sealed class TrayIcon : IDisposable
{
    private const uint Add = 0, Delete = 2, IconMessage = 0x8000 + 47;
    private const uint LeftUp = 0x202, RightUp = 0x205, Select = 0x400, KeySelect = 0x401;
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Window window;
    private readonly SubclassProc callback;
    private IconData data;
    private bool installed, added;
    public bool MinimizeToTray { get; set; } = true;
    public event Action? ExitRequested;
    public bool Hidden { get; private set; }
    public event Action? Restored;
    public event Action<bool>? PowerChanged;
    private readonly nint powerRegistration;

    public TrayIcon(Window window, string iconPath)
    {
        this.window = window;
        callback = ProcessMessage;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        int size = GetSystemMetricsForDpi(49, GetDpiForWindow(hwnd)); // SM_CXSMICON
        data = new IconData
        {
            Size = (uint)Marshal.SizeOf<IconData>(),
            Handle = hwnd,
            Id = 1,
            Flags = 1 | 2 | 4, // message, icon, tooltip
            Message = IconMessage,
            Icon = LoadImage(0, iconPath, 1, size, size, 0x10), // IMAGE_ICON, LR_LOADFROMFILE
            Tip = "硬件监控 · 左键打开，右键退出"
        };
        installed = data.Icon != 0 && SetWindowSubclass(data.Handle, callback, 1, 0);
        ChangeWindowMessageFilterEx(hwnd, taskbarCreated, 1, 0);
        if (installed) powerRegistration = RegisterSuspendResumeNotification(hwnd, 0);
        EnsureIcon();
        window.AppWindow.Changed += OnWindowChanged;
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!MinimizeToTray || Hidden || sender.Presenter is not OverlappedPresenter presenter ||
            presenter.State != OverlappedPresenterState.Minimized) return;
        Hide();
    }

    private bool EnsureIcon() => added || (added = installed && Shell_NotifyIcon(Add, ref data));

    public bool Hide()
    {
        if (!EnsureIcon()) return false;
        Hidden = true;
        window.AppWindow.Hide();
        return true;
    }

    private void Menu()
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            AppendMenu(menu, 0, 1, "打开硬件监控");
            AppendMenu(menu, 0x800, 0, "");
            AppendMenu(menu, 0, 2, "退出");
            GetCursorPos(out var point);
            SetForegroundWindow(data.Handle);
            int choice = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, data.Handle, 0);
            PostMessage(data.Handle, 0, 0, 0);
            if (choice == 1) Restore();
            if (choice == 2) ExitRequested?.Invoke();
        }
        finally { DestroyMenu(menu); }
    }

    private nint ProcessMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint reference)
    {
        if (message == 0x218) // WM_POWERBROADCAST
        {
            try
            {
                if (wParam == 4) PowerChanged?.Invoke(true); // PBT_APMSUSPEND
                if (wParam is 18 or 7) // Automatic resume, user resume
                {
                    PowerChanged?.Invoke(false);
                    if (added) added = Shell_NotifyIcon(1, ref data); // NIM_MODIFY
                    if (!EnsureIcon() && Hidden) window.DispatcherQueue.TryEnqueue(Restore);
                }
            }
            catch (Exception ex) { PowerLog.Write($"Power event: {ex}"); }
        }
        if (message == IconMessage)
        {
            if ((uint)lParam == RightUp) window.DispatcherQueue.TryEnqueue(Menu);
            else if ((uint)lParam is LeftUp or Select or KeySelect)
                window.DispatcherQueue.TryEnqueue(Restore);
            return 0;
        }
        if (message == taskbarCreated)
        {
            added = false;
            if (!EnsureIcon() && Hidden) window.DispatcherQueue.TryEnqueue(Restore);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    public void Restore()
    {
        if (window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.Restore();
        window.AppWindow.Show();
        window.Activate();
        Hidden = false;
        Restored?.Invoke();
    }

    public void Dispose()
    {
        if (powerRegistration != 0) UnregisterSuspendResumeNotification(powerRegistration);
        window.AppWindow.Changed -= OnWindowChanged;
        if (added) Shell_NotifyIcon(Delete, ref data);
        Hidden = false;
        if (installed) RemoveWindowSubclass(data.Handle, callback, 1);
        if (data.Icon != 0) DestroyIcon(data.Icon);
        data.Icon = 0;
        installed = false;
    }

    // NOTIFYICONDATAW through szTip (V2 prefix), followed by the unused fields.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public uint Size;
        public nint Handle;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(nint hwnd, uint message, uint action, nint filter);
    [DllImport("user32.dll")] private static extern nint RegisterSuspendResumeNotification(nint recipient, uint flags);
    [DllImport("user32.dll")] private static extern bool UnregisterSuspendResumeNotification(nint handle);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint msg, nuint w, nint l);

    private delegate nint SubclassProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint reference);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint command, ref IconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint instance, string path, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint reference);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
}
