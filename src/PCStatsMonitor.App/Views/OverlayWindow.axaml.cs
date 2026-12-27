using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.App.Views;

/// <summary>
/// Always-on-top, click-through desktop HUD showing CPU/GPU/RAM at a glance.
/// Covers the desktop and borderless-windowed apps (incl. most games); true
/// exclusive-fullscreen surfaces bypass the compositor and thus this window.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly SensorPump? _pump;
    private readonly Bootstrapping.AppSettings? _settings;
    private readonly Func<string?>? _fpsReader;
    private readonly DispatcherTimer _topmostWatchdog;
    private IntPtr _lastForeground;
    private int _startupTicks;

    // Parameterless ctor for the XAML designer only
    public OverlayWindow() : this(null) { }

    public OverlayWindow(SensorPump? pump, Bootstrapping.AppSettings? settings = null,
                         Func<string?>? fpsReader = null)
    {
        _pump = pump;
        _settings = settings;
        _fpsReader = fpsReader;
        InitializeComponent();
        if (_settings != null)
            Pill.ApplySettings(_settings); // before the first Apply: temps/unit come from settings

        if (_pump != null)
        {
            _pump.SnapshotPublished += OnSnapshot;
            Apply(_pump.Current);
        }

        Opened += (_, _) =>
        {
            Reposition();
            MakeClickThrough();
            PushToTop();
        };

        // SizeToContent resizes the window when live values replace the "—"
        // placeholders — re-pin the anchored corner or it walks off-screen.
        SizeChanged += (_, _) => Reposition();

        // Topmost watchdog. Games re-assert their own TOPMOST above ours, and
        // Avalonia keeps mapping the native window shortly after Opened (an
        // early one-shot pin doesn't stick). Re-pinning every tick flickers, so
        // pin on the first few ticks and then only when the foreground window
        // changes — the moment something can jump above us. Runs independent of
        // the sensor cadence. Exclusive-fullscreen games bypass the compositor
        // (nothing composited can cover them); borderless is what this wins.
        _topmostWatchdog = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _topmostWatchdog.Tick += (_, _) =>
        {
            var fg = GetForegroundWindow();
            if (fg != _lastForeground || _startupTicks < 3)
            {
                _lastForeground = fg;
                _startupTicks++;
                PushToTop();
            }
        };
        _topmostWatchdog.Start();
    }

    private void OnSnapshot(SensorSnapshot snap)
    {
        try
        {
            Dispatcher.UIThread.Post(() => Apply(snap), DispatcherPriority.Background);
        }
        catch (InvalidOperationException)
        {
            // Dispatcher shut down mid-publish (app exiting) — drop the frame.
        }
    }

    private void Apply(SensorSnapshot snap)
    {
        // FPS reading costs an ETW lookup — only when the metric is shown
        string? fps = _settings?.OverlayShowFps == true ? _fpsReader?.Invoke() : null;
        Pill.Apply(snap, fps);
    }

    /// <summary>Applies every overlay customization setting. Public: App calls it
    /// when settings change while the overlay is open (live preview).</summary>
    public void ApplySettings()
    {
        if (_settings != null)
            Pill.ApplySettings(_settings);
        Reposition();
        // Temps/unit toggles change the value strings — re-render from latest data
        if (_pump != null)
            Apply(_pump.Current);
    }

    /// <summary>Pins the pill to the configured screen place (working area, so
    /// bottom rows sit just above the taskbar). Public: App calls it when the
    /// position setting changes while the overlay is open.</summary>
    public void Reposition()
    {
        // Dock to the user-chosen monitor; fall back to primary when the index is
        // stale (monitor unplugged / resolution reshuffle).
        var all = Screens.All;
        int monIdx = _settings?.OverlayMonitorIndex ?? 0;
        var screen = (monIdx >= 0 && monIdx < all.Count)
            ? all[monIdx]
            : (Screens.Primary ?? (all.Count > 0 ? all[0] : null));
        if (screen is null) return;
        var area = screen.WorkingArea;
        double scale = RenderScaling;
        int w = (int)(Bounds.Width * scale);
        int h = (int)(Bounds.Height * scale);
        // User-tunable pixel gaps from the docked edges
        int padX = _settings?.OverlayOffsetX ?? 16;
        int padY = _settings?.OverlayOffsetY ?? 16;

        var pos = _settings?.OverlayPosition ?? Bootstrapping.OverlayPosition.TopRight;
        int x = pos switch
        {
            Bootstrapping.OverlayPosition.TopLeft or Bootstrapping.OverlayPosition.BottomLeft
                => area.X + padX,
            Bootstrapping.OverlayPosition.TopCenter or Bootstrapping.OverlayPosition.BottomCenter
                => area.X + (area.Width - w) / 2,
            _ => area.X + area.Width - w - padX,
        };
        int y = pos switch
        {
            Bootstrapping.OverlayPosition.BottomLeft or Bootstrapping.OverlayPosition.BottomCenter
                or Bootstrapping.OverlayPosition.BottomRight
                => area.Y + area.Height - h - padY,
            _ => area.Y + padY,
        };
        Position = new PixelPoint(x, y);
    }

    /// <summary>
    /// WS_EX_TRANSPARENT makes every pixel ignore mouse input (clicks land on
    /// whatever is underneath); NOACTIVATE keeps it from ever taking focus and
    /// TOOLWINDOW hides it from Alt-Tab.
    /// </summary>
    private void MakeClickThrough()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;

        const int GWL_EXSTYLE = -20;
        const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000,
                   WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOOLWINDOW = 0x80;
        long style = GetWindowLongPtrW(handle, GWL_EXSTYLE).ToInt64();
        style |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        SetWindowLongPtrW(handle, GWL_EXSTYLE, new IntPtr(style));
    }

    private void PushToTop()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;
        const uint SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10;
        SetWindowPos(handle, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    protected override void OnClosed(EventArgs e)
    {
        _topmostWatchdog.Stop();
        if (_pump != null)
            _pump.SnapshotPublished -= OnSnapshot;
        base.OnClosed(e);
    }
}
