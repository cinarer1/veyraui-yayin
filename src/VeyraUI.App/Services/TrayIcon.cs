using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using VeyraUI.Presentation.Background;

namespace VeyraUI.App.Services;

/// <summary>Notification-area icon through Shell_NotifyIcon (no extra library). Balloons appear as Windows notifications.</summary>
internal sealed class TrayIcon : IDesktopNotifier, IDisposable
{
    private const int CallbackMessage = 0x8000 + 1;   // WM_APP + 1
    private const int WmLButtonUp = 0x0202, WmRButtonUp = 0x0205, NinBalloonUserClick = 0x0405;
    private const int NimAdd = 0, NimModify = 1, NimDelete = 2;
    private const int NifMessage = 1, NifIcon = 2, NifTip = 4, NifInfo = 0x10;
    private const int NiifInfo = 1;

    private readonly HwndSource _window;
    private readonly int _taskbarCreated;
    private readonly IntPtr _icon;
    private readonly bool _ownsIcon;

    public TrayIcon()
    {
        // an invisible top-level window: it receives the icon's messages and the "Explorer restarted" broadcast
        _window = new HwndSource(new HwndSourceParameters("VeyraUITray") { Width = 0, Height = 0, WindowStyle = 0 });
        _window.AddHook(Hook);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        var small = new IntPtr[1];
        _ownsIcon = Environment.ProcessPath is { } exe && ExtractIconEx(exe, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero;
        _icon = _ownsIcon ? small[0] : LoadIcon(IntPtr.Zero, new IntPtr(32512));   // IDI_APPLICATION
    }

    public event Action? Clicked;
    public event Action? BalloonClicked;
    /// <summary>Windows colors changed (the invisible window receives the broadcast even while the icon is hidden).</summary>
    public event Action? ColorsChanged;
    /// <summary>Builds the menu each time, so it follows the current language.</summary>
    public Func<ContextMenu>? Menu { get; set; }
    public bool Visible { get; private set; }

    public bool Show()
    {
        if (Visible) return true;
        var data = Data(NifMessage | NifIcon | NifTip);
        return Visible = Shell_NotifyIcon(NimAdd, ref data);
    }

    public void Show(string title, string text) => TryShowBalloon(title, text);

    public bool TryShowBalloon(string title, string text)
    {
        if (!Show()) return false;
        var data = Data(NifInfo);
        data.szInfoTitle = Cut(title, 63);
        data.szInfo = Cut(text, 255);
        data.dwInfoFlags = NiifInfo;
        return Shell_NotifyIcon(NimModify, ref data);
    }

    public void Hide()
    {
        if (!Visible) return;
        var data = Data(0);
        Shell_NotifyIcon(NimDelete, ref data);
        Visible = false;
    }

    public void Dispose()
    {
        Hide();
        _window.Dispose();
        if (_ownsIcon) DestroyIcon(_icon);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private NotifyIconData Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(), hWnd = _window.Handle, uID = 1, uFlags = flags,
        uCallbackMessage = CallbackMessage, hIcon = _icon, szTip = "VeyraUI", szInfo = "", szInfoTitle = "",
    };

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _taskbarCreated && Visible) { Visible = false; Show(); }
        else if (msg == 0x001A && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet") ColorsChanged?.Invoke();   // WM_SETTINGCHANGE
        else if (msg == CallbackMessage)
        {
            handled = true;
            switch (lParam.ToInt32())
            {
                case WmLButtonUp: Clicked?.Invoke(); break;
                case NinBalloonUserClick: BalloonClicked?.Invoke(); break;
                case WmRButtonUp when Menu != null:
                    var menu = Menu();
                    menu.Placement = PlacementMode.MousePoint;
                    SetForegroundWindow(_window.Handle);   // otherwise the menu does not close on an outside click
                    menu.IsOpen = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);
    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[] small, int count);
    [DllImport("user32.dll", EntryPoint = "LoadIconW")] private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}
