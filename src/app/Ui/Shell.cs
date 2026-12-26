using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace GpuKontrol.Ui;

/// <summary>Sistem tepsisi simgesi (Shell_NotifyIcon) ve global kısayol tuşları (RegisterHotKey).</summary>
internal sealed class Shell : IDisposable
{
    const int WM_TRAY = 0x8001, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int msg, ref NotifyIconData d);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr ExtractIconW(IntPtr inst, string file, int index);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIconData
    {
        public int Size; public IntPtr Wnd; public int Id, Flags, CallbackMessage; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int msg, int action, IntPtr info);
    static readonly int WM_TASKBARCREATED = RegisterWindowMessageW("TaskbarCreated");
    System.Windows.Threading.DispatcherTimer? _retry;

    readonly Window _win; readonly IntPtr _hwnd; readonly HwndSource _src;
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);
    readonly Dictionary<(uint Mod, uint Vk), string> _keys = new();
    readonly HashSet<uint> _held = new();
    HookProc? _proc; IntPtr _kbd;
    NotifyIconData _nid; bool _tray;
    public event Action? ShowRequested, ExitRequested;
    public event Action<Point>? MenuRequested;

    public Shell(Window win)
    {
        _win = win; _hwnd = new WindowInteropHelper(win).EnsureHandle();
        _src = HwndSource.FromHwnd(_hwnd); _src.AddHook(Hook);
        // Uygulama yönetici olarak çalışır: Explorer'ın mesajının UIPI'ye takılmaması gerekir.
        ChangeWindowMessageFilterEx(_hwnd, WM_TASKBARCREATED, 1 /*MSGFLT_ALLOW*/, IntPtr.Zero);
    }

    public void ShowTray(string tip)
    {
        IntPtr icon = ExtractIconW(IntPtr.Zero, Environment.ProcessPath!, 0);
        _nid = new NotifyIconData { Size = Marshal.SizeOf<NotifyIconData>(), Wnd = _hwnd, Id = 1, Flags = 0x7, CallbackMessage = WM_TRAY, Icon = icon, Tip = tip, Info = "", InfoTitle = "" };
        if (AddTray()) return;
        // Oturum açılışında görev çubuğu henüz hazır olmayabilir: 2 sn arayla yeniden dene.
        int left = 60;
        _retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _retry.Tick += (_, _) => { if (AddTray() || --left == 0) _retry.Stop(); };
        _retry.Start();
    }
    // Zaman aşımına uğrayan bir ekleme aslında başarılı olmuş olabilir; önce güncellemeyi dener.
    bool AddTray() => _tray = Shell_NotifyIconW(1 /*NIM_MODIFY*/, ref _nid) || Shell_NotifyIconW(0 /*NIM_ADD*/, ref _nid);
    public void HideTray() { if (_tray) { Shell_NotifyIconW(2 /*NIM_DELETE*/, ref _nid); _tray = false; } }
    public void FocusForMenu() => SetForegroundWindow(_hwnd);

    /// <summary>
    /// Kısayollar alt düzey klavye kancasıyla dinlenir: tuş başka bir programda kayıtlı olsa da çalışır
    /// ve tuş yutulmaz (End/Home diğer uygulamalarda normal çalışmaya devam eder).
    /// </summary>
    public void RegisterHotkeys(Dictionary<string, string> map)
    {
        _keys.Clear();
        foreach (var (action, text) in map)
        {
            if (TryParse(text, out uint mod, out uint vk)) _keys[(mod, vk)] = action;
            else App.Log.Warn($"Geçersiz kısayol: {action} = {text}");
        }
        if (_kbd != IntPtr.Zero) return;
        _proc = Keyboard;
        _kbd = SetWindowsHookExW(13 /*WH_KEYBOARD_LL*/, _proc, GetModuleHandleW(null), 0);
        if (_kbd == IntPtr.Zero) App.Log.Warn("Klavye kancası kurulamadı: " + Marshal.GetLastWin32Error());
    }

    IntPtr Keyboard(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            uint vk = (uint)Marshal.ReadInt32(l); int msg = (int)w;
            if (msg is 0x0101 or 0x0105) _held.Remove(vk);                 // tuş bırakıldı
            else if (msg is 0x0100 or 0x0104 && _held.Add(vk))             // ilk basış (otomatik tekrar sayılmaz)
            {
                static bool Down(int k) => (GetAsyncKeyState(k) & 0x8000) != 0;
                uint mod = (Down(0x12) ? 1u : 0) | (Down(0x11) ? 2u : 0) | (Down(0x10) ? 4u : 0) | (Down(0x5B) || Down(0x5C) ? 8u : 0);
                if (_keys.TryGetValue((mod, vk), out var action)) _win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => Core.Actions.Run(action));   // sırada bekletme
            }
        }
        return CallNextHookEx(_kbd, code, w, l);
    }

    static bool TryParse(string s, out uint mod, out uint vk)
    {
        mod = 0; vk = 0;
        foreach (var part in s.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": mod |= 2; break; case "alt": mod |= 1; break; case "shift": mod |= 4; break; case "win": mod |= 8; break;
                default: if (Enum.TryParse<Key>(part, true, out var k)) vk = (uint)KeyInterop.VirtualKeyFromKey(k); else return false; break;
            }
        }
        return vk != 0;   // tek tuş (örn. Home) da geçerli
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_TASKBARCREATED && _nid.Size != 0) AddTray();   // Explorer yeniden başladı / geç açıldı
        if (msg == WM_TRAY)
        {
            int ev = (int)(l.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONDBLCLK) ShowRequested?.Invoke();
            else if (ev == WM_RBUTTONUP) MenuRequested?.Invoke(default);
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose() { _retry?.Stop(); HideTray(); if (_kbd != IntPtr.Zero) UnhookWindowsHookEx(_kbd); _src.RemoveHook(Hook); }
}
