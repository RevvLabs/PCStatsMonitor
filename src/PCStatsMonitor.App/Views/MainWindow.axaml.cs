using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using PCStatsMonitor.App.Bootstrapping;
using PCStatsMonitor.App.ViewModels;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.App.Views;

public partial class MainWindow : Window
{
    // Parameterless ctor for Avalonia XAML designer only
    public MainWindow() : this(new MainViewModel()) { }

    private readonly MainViewModel _vm;
    private readonly SensorPump? _pump;
    private readonly AppSettings _settings;
    private readonly UpdateService? _updates;

    public MainWindow(MainViewModel vm, SensorPump? pump = null, AppSettings? settings = null,
                      UpdateService? updates = null)
    {
        _vm       = vm;
        _pump     = pump;
        _settings = settings ?? new AppSettings();
        _updates  = updates;
        DataContext = vm;
        InitializeComponent();
        WireSettingsEvents();
        ApplyTheme();

        SettingsVersionText.Text = $"v{UpdateService.CurrentVersion.ToString(3)}";
        if (_updates != null)
            _ = AutoCheckForUpdatesAsync();

        // Wire snapshot updates from pump → UI thread
        if (_pump != null)
            _pump.SnapshotPublished += OnSnapshot;

        // Pause pump when minimized OR hidden to tray, resume when shown
        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty && e.Property != IsVisibleProperty)
                return;
            bool nowVisible = IsVisible && WindowState != WindowState.Minimized;
            if (nowVisible == _uiVisible)
                return;
            _uiVisible = nowVisible;
            if (_pump != null)
                // Overlay counts as a watcher: pump must keep polling for it
                // even while this window is hidden/minimized
                _pump.WindowVisible = nowVisible || _settings.ShowOverlay;
            // Pump is paused while hidden — page out everything; OS pages back on show
            if (!nowVisible)
                Bootstrapping.WorkingSetTrimmer.Trim();
        };
    }

    // Written on UI thread, read on pump thread in OnSnapshot
    private volatile bool _uiVisible = true;

    private void OnSnapshot(SensorSnapshot snap)
    {
        // No UI work while hidden/minimized — gauges would animate unseen
        if (!_uiVisible) return;
        try
        {
            // Marshal to UI thread; use Background priority so it doesn't pre-empt user input
            Dispatcher.UIThread.Post(() =>
            {
                _vm.Apply(snap);
                if (SettingsOverlay.IsVisible && PageOverlay.IsVisible)
                    OverlayPreview.Apply(snap, null);
            }, DispatcherPriority.Background);
        }
        catch (InvalidOperationException)
        {
            // App is exiting: the dispatcher shut down between the pump publishing this
            // snapshot and our post. Dropping the frame is correct — never crash for it.
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // App/OS-initiated shutdown (tray Exit, our own Exit choice, logoff) must
        // never be intercepted — desktop.Shutdown() closes windows through here.
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            base.OnClosing(e);
            return;
        }

        switch (_settings.CloseBehavior)
        {
            case CloseBehavior.MinimizeToTray:
                e.Cancel = true;
                Hide();
                break;

            case CloseBehavior.Exit:
                e.Cancel = true;
                ExitApp();
                break;

            default: // Ask — no preference stored yet
                e.Cancel = true;
                ClosePromptOverlay.IsVisible = true;
                break;
        }
    }

    private static void ExitApp()
    {
        // Shutdown() (unlike TryShutdown) overrides window-closing cancellation and
        // runs the desktop.Exit cleanup chain (pump/tray/guard disposal).
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    private void ApplyPromptChoice(CloseBehavior choice)
    {
        ClosePromptOverlay.IsVisible = false;
        if (RememberChoiceCheck.IsChecked == true)
        {
            _settings.CloseBehavior = choice;
            _settings.Save();
            // The settings page may be open underneath the prompt — its radios
            // still show the pre-choice preference
            if (SettingsOverlay.IsVisible)
                PopulateSettings();
        }
        if (choice == CloseBehavior.MinimizeToTray)
            Hide();
        else
            ExitApp();
    }

    private void OnPromptTrayClick(object? sender, RoutedEventArgs e) =>
        ApplyPromptChoice(CloseBehavior.MinimizeToTray);

    private void OnPromptExitClick(object? sender, RoutedEventArgs e) =>
        ApplyPromptChoice(CloseBehavior.Exit);

    // True while OnSettingsClick populates the controls — their change events
    // must not commit half-populated state
    private bool _suppressSettingEvents;

    /// <summary>Instant-apply: every control in the settings panel commits on
    /// change so the user sees the overlay update live; Done only closes.</summary>
    private void WireSettingsEvents()
    {
        // Sidebar nav — switches the visible page; not a setting, so no commit
        NavGeneral.IsCheckedChanged    += (_, _) => UpdateSettingsPage();
        NavDisplay.IsCheckedChanged    += (_, _) => UpdateSettingsPage();
        WireDisplayPage();
        NavOverlay.IsCheckedChanged    += (_, _) => UpdateSettingsPage();
        NavAppearance.IsCheckedChanged += (_, _) => UpdateSettingsPage();
        NavShortcuts.IsCheckedChanged  += (_, _) => UpdateSettingsPage();
        WireShortcutsPage();

        SettingCloseBehavior.SelectionChanged += (_, _) => CommitSettings();
        SettingStartup.IsCheckedChanged    += (_, _) => CommitSettings();
        SettingOverlayCheck.IsCheckedChanged += (_, _) => CommitSettings();
        SettingOverlayPos.SelectionChanged   += (_, _) => CommitSettings();
        SettingOverlaySize.SelectionChanged  += (_, _) => CommitSettings();
        SettingOverlayMonitor.SelectionChanged += (_, _) => CommitSettings();
        SettingShowFps.IsCheckedChanged  += (_, _) => CommitSettings();
        SettingShowCpu.IsCheckedChanged  += (_, _) => CommitSettings();
        SettingShowGpu.IsCheckedChanged  += (_, _) => CommitSettings();
        SettingShowRam.IsCheckedChanged  += (_, _) => CommitSettings();
        SettingShowDisk.IsCheckedChanged += (_, _) => CommitSettings();
        SettingShowTemps.IsCheckedChanged += (_, _) => CommitSettings();
        SettingOverlayIcons.IsCheckedChanged += (_, _) => CommitSettings();
        SettingPotato.IsCheckedChanged   += (_, _) => CommitSettings();
        SettingMonotone.IsCheckedChanged += (_, _) => CommitSettings();
        SettingOverlayBg.SelectionChanged += (_, _) => CommitSettings();
        SettingCorner.SelectionChanged    += (_, _) => CommitSettings();
        SettingOverlayFont.SelectionChanged += (_, _) => CommitSettings();
        SettingTempUnit.SelectionChanged += (_, _) => CommitSettings();
        SettingFontSize.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty)
                CommitSettings();
        };
        SettingOpacity.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty)
                CommitSettings();
        };
        SettingOffsetY.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty)
                CommitSettings();
        };
        SettingOffsetX.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty)
                CommitSettings();
        };
    }

    /// <summary>Shows the settings page for the selected sidebar tab.</summary>
    private void UpdateSettingsPage()
    {
        PageGeneral.IsVisible    = NavGeneral.IsChecked == true;
        PageDisplay.IsVisible    = NavDisplay.IsChecked == true;
        PageOverlay.IsVisible    = NavOverlay.IsChecked == true;
        PageAppearance.IsVisible = NavAppearance.IsChecked == true;
        PageShortcuts.IsVisible  = NavShortcuts.IsChecked == true;
        if (!PageShortcuts.IsVisible)
            CancelShortcutRecording();
        if (PageOverlay.IsVisible)
            RefreshOverlayPreview();
    }

    /// <summary>The position picker lists spots row by row, left to right; the
    /// OverlayPosition enum goes right to left. The mapping is its own inverse.</summary>
    private static int MirrorPositionIndex(int index) => index / 3 * 3 + 2 - index % 3;

    private void RefreshOverlayPreview()
    {
        OverlayPreview.ApplySettings(_settings);
        if (_pump != null)
            OverlayPreview.Apply(_pump.Current, null);
        var overlayKey = HotkeyGesture.Parse(_settings.HotkeyOverlay);
        OverlayHotkeyBadge.IsVisible = overlayKey is not null;
        OverlayHotkeyText.Text = overlayKey?.ToString() ?? "";
    }

    private void CommitSettings()
    {
        if (_suppressSettingEvents)
            return;

        // An overlay with zero metrics is an empty pill — clamp back to CPU
        if (SettingShowFps.IsChecked != true
            && SettingShowCpu.IsChecked != true && SettingShowGpu.IsChecked != true
            && SettingShowRam.IsChecked != true && SettingShowDisk.IsChecked != true)
        {
            _suppressSettingEvents = true;
            SettingShowCpu.IsChecked = true;
            _suppressSettingEvents = false;
        }

        _settings.CloseBehavior = SettingCloseBehavior.SelectedIndex switch
        {
            0 => CloseBehavior.MinimizeToTray,
            1 => CloseBehavior.Exit,
            _ => CloseBehavior.Ask,
        };
        _settings.StartWithWindows = SettingStartup.IsChecked == true;
        _settings.ShowOverlay = SettingOverlayCheck.IsChecked == true;
        if (SettingOverlayPos.SelectedIndex >= 0)
            _settings.OverlayPosition = (OverlayPosition)MirrorPositionIndex(SettingOverlayPos.SelectedIndex);
        if (SettingOverlaySize.SelectedIndex >= 0)
            _settings.OverlaySize = (OverlaySize)SettingOverlaySize.SelectedIndex;
        if (SettingOverlayMonitor.SelectedIndex >= 0)
            _settings.OverlayMonitorIndex = SettingOverlayMonitor.SelectedIndex;
        _settings.OverlayShowFps  = SettingShowFps.IsChecked == true;
        _settings.OverlayShowCpu  = SettingShowCpu.IsChecked == true;
        _settings.OverlayShowGpu  = SettingShowGpu.IsChecked == true;
        _settings.OverlayShowRam  = SettingShowRam.IsChecked == true;
        _settings.OverlayShowDisk = SettingShowDisk.IsChecked == true;
        _settings.OverlayShowTemps = SettingShowTemps.IsChecked == true;
        _settings.OverlayFontSize = SettingFontSize.Value;
        _settings.OverlayOpacity = SettingOpacity.Value / 100.0;
        if (SettingOverlayBg.SelectedIndex >= 0)
            _settings.OverlayBackground = (OverlayBackground)SettingOverlayBg.SelectedIndex;
        if (SettingCorner.SelectedIndex >= 0)
            _settings.OverlayCorner = (OverlayCorner)SettingCorner.SelectedIndex;
        _settings.OverlayOffsetY = (int)SettingOffsetY.Value;
        _settings.OverlayOffsetX = (int)SettingOffsetX.Value;
        _settings.OverlayIcons = SettingOverlayIcons.IsChecked == true;
        _settings.PotatoMode = SettingPotato.IsChecked == true;
        _settings.Monotone = SettingMonotone.IsChecked == true;
        if (SettingOverlayFont.SelectedIndex >= 0)
            _settings.OverlayFontIndex = SettingOverlayFont.SelectedIndex;
        if (SettingTempUnit.SelectedIndex >= 0)
            _settings.TemperatureUnit = (TemperatureUnit)SettingTempUnit.SelectedIndex;
        SettingFontSizeValue.Text = SettingFontSize.Value.ToString("0.#");
        SettingOpacityValue.Text = $"{SettingOpacity.Value:0}%";
        SettingOffsetYValue.Text = $"{SettingOffsetY.Value:0}";
        SettingOffsetXValue.Text = $"{SettingOffsetX.Value:0}";
        ApplyTheme();
        _settings.Save(); // Changed event → App syncs overlay/tray live
        RefreshOverlayPreview();
        if (_pump != null)
            _vm.Apply(_pump.Current); // unit change shows on the dashboard at once
    }

    /// <summary>Applies potato/monotone to the dashboard: gauge animation mode,
    /// accent colors (panel Tags feed the accent dot + gauge arc via binding).</summary>
    private void ApplyTheme()
    {
        Controls.CircularGauge.SetPotatoMode(_settings.PotatoMode);
        bool mono = _settings.Monotone;
        SnapshotFormatter.TemperatureUnit = _settings.TemperatureUnit;
        CpuPanel.Tag = mono ? "C9CBCF" : "3987E5";
        GpuPanel.Tag = mono ? "C9CBCF" : "D55181";
        MemPanel.Tag = mono ? "C9CBCF" : "199E70";
        StoPanel.Tag = mono ? "C9CBCF" : "C98500";
        var live = new Avalonia.Media.SolidColorBrush(
            Avalonia.Media.Color.Parse(mono ? "#8A8D93" : "#2ECC71"));
        LiveDot.Fill = live;
        LiveText.Foreground = live;
    }

    // ── Display page: hardware brightness/contrast ──────────────────────────
    // Values are read from and written to the monitors themselves; the app keeps
    // no copy, so nothing is reapplied on settings saves or at startup.

#if WINDOWS
    private IReadOnlyList<PCStatsMonitor.Providers.Windows.ControllableMonitor> _displays = [];
#endif
    private readonly List<(Slider Slider, bool IsContrast, Action<int> Apply)> _displaySliders = new();
    private bool _syncingDisplaySliders;
    private int _displayScanId;

    private void WireDisplayPage()
    {
        SettingLinkDisplays.IsCheckedChanged += (_, _) =>
        {
            if (_suppressSettingEvents) return;
            _settings.LinkDisplays = SettingLinkDisplays.IsChecked == true;
            _settings.Save();
        };
        DisplayDayPreset.Click   += (_, _) => ApplyDisplayPreset(80, 60);
        DisplayNightPreset.Click += (_, _) => ApplyDisplayPreset(25, 45);
        DisplayRedetect.Click    += (_, _) => DetectDisplays();
    }

    /// <summary>Scans monitors off the UI thread (DDC/CI reads are slow) and rebuilds the cards.</summary>
    private void DetectDisplays()
    {
        ReleaseDisplays();
        DisplayStatusText.Text = "Detecting displays…";
        DisplayStatusText.IsVisible = true;
#if WINDOWS
        int scanId = ++_displayScanId;
        _ = Task.Run(() =>
        {
            IReadOnlyList<PCStatsMonitor.Providers.Windows.ControllableMonitor> found;
            try { found = PCStatsMonitor.Providers.Windows.MonitorBrightnessController.Detect(); }
            catch { found = []; }

            Dispatcher.UIThread.Post(() =>
            {
                // A newer scan started, or the page closed meanwhile: drop this result
                if (scanId != _displayScanId || !SettingsOverlay.IsVisible)
                {
                    foreach (var m in found) m.Dispose();
                    return;
                }
                _displays = found;
                BuildDisplayCards();
            });
        });
#else
        DisplayStatusText.Text = "Display control is only available on Windows.";
#endif
    }

    private void ReleaseDisplays()
    {
        _displayScanId++;
        _displaySliders.Clear();
        DisplayCardsPanel.Children.Clear();
#if WINDOWS
        foreach (var m in _displays) m.Dispose();
        _displays = [];
#endif
    }

#if WINDOWS
    private void BuildDisplayCards()
    {
        DisplayCardsPanel.Children.Clear();
        _displaySliders.Clear();

        if (_displays.Count == 0)
        {
            DisplayStatusText.Text = "No displays found.";
            return;
        }
        bool anyControllable = _displays.Any(m => m.Brightness is not null || m.Contrast is not null);
        DisplayStatusText.Text = anyControllable ? "" :
            "None of your displays answered over DDC/CI. Turn on DDC/CI in the monitor's own menu, or connect it directly instead of through a dock or KVM.";
        DisplayStatusText.IsVisible = !anyControllable;

        foreach (var monitor in _displays)
            DisplayCardsPanel.Children.Add(BuildDisplayCard(monitor));
    }

    private Control BuildDisplayCard(PCStatsMonitor.Providers.Windows.ControllableMonitor monitor)
    {
        var header = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(StrokeIcon(monitor.IsInternal ? LaptopIcon : MonitorIcon));
        header.Children.Add(new TextBlock
        {
            Text = monitor.DisplayName,
            FontSize = 13, FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Foreground = Brush("#ECEDEF"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 300,
        });
        header.Children.Add(new Border
        {
            Background = Brush("#14233A"), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Child = new TextBlock { Text = monitor.ConnectionLabel, FontSize = 10, Foreground = Brush("#7FB3F0") },
        });

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(header);
        body.Children.Add(BuildAdjustRow(SunIcon, "Brightness", monitor.Brightness, false, monitor.SetBrightness,
            "Brightness isn't adjustable on this display."));
        body.Children.Add(BuildAdjustRow(ContrastIcon, "Contrast", monitor.Contrast, true, monitor.SetContrast,
            monitor.IsInternal ? "Built-in screens don't support contrast." : "Contrast isn't adjustable on this display."));

        return new Border
        {
            Background = Brush("#17181A"), BorderBrush = Brush("#232428"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10),
            Child = body,
        };
    }
#endif

    private const string MonitorIcon  = "M2 2.5 H14 V10.5 H2 Z M5.5 14 H10.5 M8 10.5 V14";
    private const string LaptopIcon   = "M3 3 H13 V10 H3 Z M1.5 12.5 H14.5";
    private const string SunIcon      = "M5.2 8 A2.8 2.8 0 0 1 10.8 8 A2.8 2.8 0 0 1 5.2 8 M8 1.5 V3.2 M8 12.8 V14.5 M1.5 8 H3.2 M12.8 8 H14.5 M3.6 3.6 L4.8 4.8 M11.2 11.2 L12.4 12.4 M12.4 3.6 L11.2 4.8 M4.8 11.2 L3.6 12.4";
    private const string ContrastIcon = "M2 8 A6 6 0 1 1 14 8 A6 6 0 1 1 2 8 M8 2 V14";

    private static Avalonia.Controls.Shapes.Path StrokeIcon(string data) => new()
    {
        Data = Avalonia.Media.Geometry.Parse(data),
        Width = 15, Height = 15, Stretch = Avalonia.Media.Stretch.Uniform,
        Stroke = Brush("#9A9DA3"), StrokeThickness = 1.4,
        StrokeLineCap = Avalonia.Media.PenLineCap.Round, StrokeJoin = Avalonia.Media.PenLineJoin.Round,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
    };

    private Control BuildAdjustRow(string iconData, string name, int? value, bool isContrast, Action<int> apply, string unsupported)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,36"), Margin = new Thickness(0, 2, 0, 0) };
        row.Children.Add(StrokeIcon(iconData));
        ToolTip.SetTip(row.Children[0], name);

        if (value is not int start)
        {
            var note = new TextBlock
            {
                Text = unsupported, FontSize = 11, Foreground = Brush("#6E7176"),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(0, 6),
            };
            Grid.SetColumn(note, 1);
            Grid.SetColumnSpan(note, 2);
            row.Children.Add(note);
            return row;
        }

        var slider = new Slider
        {
            Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, Value = start,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        var readout = new TextBlock
        {
            Text = start.ToString(), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Foreground = Brush("#ECEDEF"), TextAlignment = Avalonia.Media.TextAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(readout, 2);
        row.Children.Add(slider);
        row.Children.Add(readout);
        _displaySliders.Add((slider, isContrast, apply));

        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty) return;
            int v = (int)Math.Round(slider.Value);
            readout.Text = v.ToString();
            apply(v);

            // "Link all": mirror this value onto the same kind of slider on every other display
            if (_syncingDisplaySliders || _settings.LinkDisplays != true) return;
            _syncingDisplaySliders = true;
            foreach (var other in _displaySliders)
                if (other.Slider != slider && other.IsContrast == isContrast)
                    other.Slider.Value = v;
            _syncingDisplaySliders = false;
        };
        return row;
    }

    private void ApplyDisplayPreset(int brightness, int contrast)
    {
        _syncingDisplaySliders = true; // each slider sets its own display; no mirroring needed
        foreach (var (slider, isContrast, _) in _displaySliders)
            slider.Value = isContrast ? contrast : brightness;
        _syncingDisplaySliders = false;
    }

    private static Avalonia.Media.SolidColorBrush Brush(string hex) =>
        new(Avalonia.Media.Color.Parse(hex));

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => OpenSettingsPage();

    /// <summary>Opens the settings page (no-op if already open). Public: the
    /// "Open settings" global shortcut calls it.</summary>
    public void OpenSettingsPage()
    {
        if (SettingsOverlay.IsVisible) return;
        PopulateSettings();
        SettingsOverlay.IsVisible = true;
        DetectDisplays();
    }

    // ── Shortcuts page: global, user-rebindable hotkeys ──────────────────────

    /// <summary>Set by App on Windows. Null elsewhere: the page then only lists the keys.</summary>
    public GlobalHotkeys? Hotkeys
    {
        get => _hotkeys;
        set
        {
            _hotkeys = value;
            if (value != null && OperatingSystem.IsWindows())
                value.StatusChanged += () => Dispatcher.UIThread.Post(() =>
                {
                    if (SettingsOverlay.IsVisible && _recordingAction is null) BuildShortcutRows();
                });
        }
    }
    private GlobalHotkeys? _hotkeys;
    private HotkeyAction? _recordingAction;

    private static readonly (HotkeyAction Action, string Title, string Description)[] ShortcutInfo =
    {
        (HotkeyAction.OpenDashboard, "Open dashboard", "Brings the PC Stats window to the front"),
        (HotkeyAction.OpenSettings,  "Open settings",  "Opens the window straight to Settings"),
        (HotkeyAction.ToggleOverlay, "Toggle overlay", "Shows or hides the in-game pill"),
    };

    private string GetHotkeyText(HotkeyAction action) => action switch
    {
        HotkeyAction.OpenDashboard => _settings.HotkeyDashboard,
        HotkeyAction.OpenSettings  => _settings.HotkeySettings,
        _                          => _settings.HotkeyOverlay,
    };

    private void SetHotkeyText(HotkeyAction action, string text)
    {
        switch (action)
        {
            case HotkeyAction.OpenDashboard: _settings.HotkeyDashboard = text; break;
            case HotkeyAction.OpenSettings:  _settings.HotkeySettings = text; break;
            default:                         _settings.HotkeyOverlay = text; break;
        }
    }

    private void WireShortcutsPage()
    {
        // Tunnel + handledEventsToo: see keys before any focused control eats them
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        ShortcutsReset.Click += (_, _) =>
        {
            CancelShortcutRecording();
            var defaults = new AppSettings();
            _settings.HotkeyDashboard = defaults.HotkeyDashboard;
            _settings.HotkeySettings  = defaults.HotkeySettings;
            _settings.HotkeyOverlay   = defaults.HotkeyOverlay;
            _settings.Save();
            BuildShortcutRows();
            RefreshOverlayPreview();
        };
    }

    private void BuildShortcutRows()
    {
        ShortcutRows.Children.Clear();
        for (int i = 0; i < ShortcutInfo.Length; i++)
        {
            var (action, title, description) = ShortcutInfo[i];
            if (i > 0)
                ShortcutRows.Children.Add(new Border { Classes = { "divider" } });

            var text = new StackPanel { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, Classes = { "rowTitle" } });
            text.Children.Add(new TextBlock { Text = description, Classes = { "rowSub" } });

            var keys = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            bool recording = _recordingAction == action;
            var gesture = HotkeyGesture.Parse(GetHotkeyText(action));
            if (recording)
            {
                keys.Children.Add(new TextBlock
                {
                    Text = "Press the new keys…", FontSize = 11, Foreground = Brush("#7FB3F0"),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                });
            }
            else if (gesture is null)
            {
                keys.Children.Add(new TextBlock
                {
                    Text = "Off", FontSize = 11, Foreground = Brush("#6E7176"),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                });
            }
            else
            {
                var parts = gesture.Parts;
                for (int p = 0; p < parts.Count; p++)
                {
                    if (p > 0)
                        keys.Children.Add(new TextBlock
                        {
                            Text = "+", FontSize = 11, Foreground = Brush("#6E7176"),
                            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        });
                    keys.Children.Add(new Border { Classes = { "kbd" }, Child = new TextBlock { Text = parts[p] } });
                }
                if (OperatingSystem.IsWindows() && _hotkeys?.IsInUse(action) == true)
                    keys.Children.Add(new Border
                    {
                        Background = Brush("#3A1616"), CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(7, 1), Margin = new Thickness(6, 0, 0, 0),
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        Child = new TextBlock { Text = "In use", FontSize = 10, Foreground = Brush("#F08080") },
                    });
            }

            var change = new Button
            {
                Content = recording ? "Cancel" : "Change", Classes = { "ghost" },
                Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            if (recording) change.Classes.Add("recording");
            change.Click += (_, _) =>
            {
                if (_recordingAction == action) CancelShortcutRecording();
                else StartShortcutRecording(action);
            };

            var right = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            right.Children.Add(keys);
            right.Children.Add(change);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 52 };
            row.Children.Add(text);
            Grid.SetColumn(right, 1);
            row.Children.Add(right);
            ShortcutRows.Children.Add(row);
        }
    }

    private void StartShortcutRecording(HotkeyAction action)
    {
        _recordingAction = action;
        // Release every global hotkey so the combo being typed reaches this window
        if (OperatingSystem.IsWindows())
            _hotkeys?.Suspend();
        SetShortcutHint("Press the new keys. Esc cancels, Backspace turns this shortcut off.", false);
        BuildShortcutRows();
    }

    private void CancelShortcutRecording()
    {
        if (_recordingAction is null) return;
        EndShortcutRecording();
    }

    private void EndShortcutRecording()
    {
        _recordingAction = null;
        if (OperatingSystem.IsWindows())
            _hotkeys?.Apply(_settings.GetHotkeyBindings());
        SetShortcutHint("Click Change, then press the new keys. Esc cancels, Backspace turns it off.", false);
        BuildShortcutRows();
    }

    private void SetShortcutHint(string text, bool isError)
    {
        ShortcutHint.Text = text;
        ShortcutHint.Foreground = Brush(isError ? "#F08080" : "#6E7176");
    }

    private void OnShortcutKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (_recordingAction is not HotkeyAction action) return;
        e.Handled = true;

        switch (e.Key)
        {
            case Avalonia.Input.Key.Escape:
                CancelShortcutRecording();
                return;
            case Avalonia.Input.Key.Back or Avalonia.Input.Key.Delete:
                SetHotkeyText(action, "");
                _settings.Save();
                EndShortcutRecording();
                RefreshOverlayPreview();
                return;
        }

        uint? vk = ToVirtualKey(e.Key);
        if (vk is null) return; // modifier alone (or an unsupported key): keep listening

        var mods = HotkeyModifiers.None;
        if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control)) mods |= HotkeyModifiers.Control;
        if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Alt))     mods |= HotkeyModifiers.Alt;
        if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift))   mods |= HotkeyModifiers.Shift;
        if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Meta))    mods |= HotkeyModifiers.Win;

        var gesture = new HotkeyGesture(mods, vk.Value);
        if (!gesture.IsValid)
        {
            SetShortcutHint($"{gesture} would block normal typing. Add Ctrl, Alt or Win.", true);
            return;
        }
        foreach (var (other, title, _) in ShortcutInfo)
        {
            if (other != action && HotkeyGesture.Parse(GetHotkeyText(other)) == gesture)
            {
                SetShortcutHint($"{gesture} is already used for \"{title}\". Pick another combination.", true);
                return;
            }
        }

        SetHotkeyText(action, gesture.ToString());
        _settings.Save();
        EndShortcutRecording();
        RefreshOverlayPreview();
    }

    /// <summary>Avalonia key → Win32 virtual-key for the keys HotkeyGesture supports.</summary>
    private static uint? ToVirtualKey(Avalonia.Input.Key key)
    {
        if (key >= Avalonia.Input.Key.A && key <= Avalonia.Input.Key.Z)
            return 0x41u + (uint)(key - Avalonia.Input.Key.A);
        if (key >= Avalonia.Input.Key.D0 && key <= Avalonia.Input.Key.D9)
            return 0x30u + (uint)(key - Avalonia.Input.Key.D0);
        if (key >= Avalonia.Input.Key.F1 && key <= Avalonia.Input.Key.F24)
            return 0x70u + (uint)(key - Avalonia.Input.Key.F1);
        return null;
    }

    /// <summary>Loads current settings into the page controls. Must run every
    /// time the page becomes visible — a page left open across hide-to-tray or
    /// a close-prompt choice holds stale radios, and CommitSettings would write
    /// that stale state back over the user's saved preference.</summary>
    private void PopulateSettings()
    {
        _suppressSettingEvents = true;
        SettingCloseBehavior.SelectedIndex = _settings.CloseBehavior switch
        {
            CloseBehavior.MinimizeToTray => 0,
            CloseBehavior.Exit           => 1,
            _                            => 2,
        };
        SettingStartup.IsChecked = _settings.StartWithWindows;
        SettingLinkDisplays.IsChecked = _settings.LinkDisplays;
        SettingOverlayCheck.IsChecked = _settings.ShowOverlay;
        // ComboBox item orders mirror the OverlayPosition / OverlaySize enum orders
        SettingOverlayPos.SelectedIndex = MirrorPositionIndex((int)_settings.OverlayPosition);
        SettingOverlaySize.SelectedIndex = (int)_settings.OverlaySize;
        PopulateMonitors();
        SettingShowFps.IsChecked  = _settings.OverlayShowFps;
        SettingShowCpu.IsChecked  = _settings.OverlayShowCpu;
        SettingShowGpu.IsChecked  = _settings.OverlayShowGpu;
        SettingShowRam.IsChecked  = _settings.OverlayShowRam;
        SettingShowDisk.IsChecked = _settings.OverlayShowDisk;
        SettingShowTemps.IsChecked = _settings.OverlayShowTemps;
        SettingFontSize.Value = _settings.OverlayFontSize;
        SettingOpacity.Value = _settings.OverlayOpacity * 100.0;
        SettingOverlayBg.SelectedIndex = (int)_settings.OverlayBackground;
        SettingCorner.SelectedIndex = (int)_settings.OverlayCorner;
        SettingOffsetY.Value = _settings.OverlayOffsetY;
        SettingOffsetX.Value = _settings.OverlayOffsetX;
        SettingOverlayIcons.IsChecked = _settings.OverlayIcons;
        SettingPotato.IsChecked = _settings.PotatoMode;
        SettingMonotone.IsChecked = _settings.Monotone;
        SettingOverlayFont.SelectedIndex = _settings.OverlayFontIndex;
        SettingTempUnit.SelectedIndex = (int)_settings.TemperatureUnit;
        SettingFontSizeValue.Text = _settings.OverlayFontSize.ToString("0.#");
        SettingOpacityValue.Text = $"{_settings.OverlayOpacity * 100:0}%";
        SettingOffsetYValue.Text = _settings.OverlayOffsetY.ToString();
        SettingOffsetXValue.Text = _settings.OverlayOffsetX.ToString();
        _suppressSettingEvents = false;
        RefreshOverlayPreview();
        BuildShortcutRows();
        // Reset a stale "Up to date"/"Check failed" label from a previous visit
        if (_pendingUpdate is null && !_updateBusy)
            SettingsUpdateButton.Content = "Check for updates";
    }

    private void OnSettingsDoneClick(object? sender, RoutedEventArgs e) => ShowDashboard();

    /// <summary>Closes the settings page (if open) and shows the dashboard. Public: the
    /// "Open dashboard" global shortcut calls it.</summary>
    public void ShowDashboard()
    {
        if (!SettingsOverlay.IsVisible) return;
        CancelShortcutRecording();
        SettingsOverlay.IsVisible = false;
        ReleaseDisplays(); // frees DDC/CI handles; the page re-reads live values next time
    }

    /// <summary>Keeps the settings-page overlay toggle in sync when the Alt+M
    /// global hotkey flips ShowOverlay while the page is open.</summary>
    /// <summary>Fills the monitor picker from the live display list; the row is
    /// hidden entirely on single-monitor machines. Runs under _suppressSettingEvents
    /// (called from PopulateSettings), so rebuilding items won't commit.</summary>
    private void PopulateMonitors()
    {
        var all = Screens?.All;
        int count = all?.Count ?? 0;
        OverlayMonitorRow.IsVisible = count > 0;
        if (count == 0)
            return;

        var labels = new System.Collections.Generic.List<string>(count);
#if WINDOWS
        var identities = PCStatsMonitor.Providers.Windows.MonitorBrightnessController.GetIdentities();
#endif
        for (int i = 0; i < count; i++)
        {
            var b = all![i].Bounds;
            string tag = all[i].IsPrimary ? " (primary)" : string.Empty;
            string monitorName = $"Display {i + 1}";
#if WINDOWS
            // Match by desktop position, not list order: Avalonia and Win32 may enumerate differently
            var match = identities.FirstOrDefault(m =>
                m.Left == b.X && m.Top == b.Y && m.Width == b.Width && m.Height == b.Height);
            if (match is not null)
                monitorName = match.DisplayName;
#endif
            monitorName += tag;

            labels.Add($"{monitorName} — {b.Width}×{b.Height}");
        }
        SettingOverlayMonitor.ItemsSource = labels;
        SettingOverlayMonitor.SelectedIndex = Math.Clamp(_settings.OverlayMonitorIndex, 0, count - 1);
    }

    public void RefreshOverlayToggle()
    {
        if (!SettingsOverlay.IsVisible)
            return;
        _suppressSettingEvents = true;
        SettingOverlayCheck.IsChecked = _settings.ShowOverlay;
        _suppressSettingEvents = false;
    }

    // ── Updates (Discord-style) ────────────────────────────────────────────
    // Zip release asset: downloaded + staged silently in the background, then
    // the banner offers a one-click "Restart now" (dismissing is fine — the
    // pending update applies automatically at the next launch). Releases
    // without a zip fall back to the silent installer.

    private UpdateInfo? _pendingUpdate;
    private bool _updateStaged;
    private bool _updateBusy;
    // Progress<T>.Report posts to the UI thread asynchronously, so the final
    // "100%" report can land AFTER the completion handler already set the button
    // to "Restart to update" — clobbering it back to a stuck "Downloading… 100%".
    // The download phase gates the progress text: cleared before the terminal
    // state, a late-arriving report becomes a no-op.
    private bool _downloadingProgress;

    private async Task AutoCheckForUpdatesAsync()
    {
        // Off the startup critical path; failures (offline, rate limit) are silent —
        // the settings-page button remains as the manual retry
        await Task.Delay(TimeSpan.FromSeconds(5));
        try
        {
            var info = await _updates!.CheckAsync();
            if (info is null)
                return;
            if (info.IsZipPatch)
            {
                // Silent background download; the user only ever sees "ready"
                await _updates.DownloadAndStageAsync(info, progress: null);
                Dispatcher.UIThread.Post(() => ShowUpdateReady(info));
            }
            else
            {
                Dispatcher.UIThread.Post(() => ShowUpdateAvailable(info));
            }
        }
        catch { }
    }

    /// <summary>Zip patch staged — one restart applies it.</summary>
    private void ShowUpdateReady(UpdateInfo info)
    {
        _pendingUpdate = info;
        _updateStaged = true;
        UpdateBannerText.Text = $"PC Stats Monitor {info.TagName} is ready — restart to apply";
        UpdateBannerButton.Content = "Restart now";
        UpdateBanner.IsVisible = true;
        SettingsUpdateButton.Content = "Restart to update";
    }

    /// <summary>Installer fallback — needs an explicit download+install click.</summary>
    private void ShowUpdateAvailable(UpdateInfo info)
    {
        _pendingUpdate = info;
        UpdateBannerText.Text = $"PC Stats Monitor {info.TagName} is available";
        UpdateBannerButton.Content = "Update now";
        UpdateBanner.IsVisible = true;
        SettingsUpdateButton.Content = $"Update to {info.TagName}";
    }

    private void OnUpdateNowClick(object? sender, RoutedEventArgs e) =>
        _ = ApplyUpdateAsync();

    private void OnUpdateDismissClick(object? sender, RoutedEventArgs e) =>
        UpdateBanner.IsVisible = false;

    /// <summary>Settings-page button: manual check while idle, apply once an
    /// update is known.</summary>
    private async void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (_updates is null || _updateBusy)
            return;

        if (_pendingUpdate != null)
        {
            await ApplyUpdateAsync();
            return;
        }

        _updateBusy = true;
        SettingsUpdateButton.Content = "Checking…";
        try
        {
            var info = await _updates.CheckAsync();
            if (info is null)
            {
                SettingsUpdateButton.Content = "Up to date";
            }
            else if (info.IsZipPatch)
            {
                _downloadingProgress = true;
                var progress = new Progress<double>(p =>
                {
                    if (_downloadingProgress)
                        SettingsUpdateButton.Content = $"Downloading… {p * 100:0}%";
                });
                await _updates.DownloadAndStageAsync(info, progress);
                _downloadingProgress = false;
                ShowUpdateReady(info);
            }
            else
            {
                ShowUpdateAvailable(info);
            }
        }
        catch
        {
            SettingsUpdateButton.Content = "Check failed — retry";
        }
        finally
        {
            _downloadingProgress = false;
            _updateBusy = false;
        }
    }

    private async Task ApplyUpdateAsync()
    {
        if (_updates is null || _pendingUpdate is null || _updateBusy)
            return;

        if (_updateStaged)
        {
            // Swap script waits for this process to exit, patches the install
            // dir, and relaunches the updated app
            _updates.RestartToApply();
            ExitApp();
            return;
        }

        // Installer fallback: download, hand off, exit so it can replace our files
        _updateBusy = true;
        void SetStatus(string text)
        {
            UpdateBannerButton.Content = text;
            SettingsUpdateButton.Content = text;
        }
        _downloadingProgress = true;
        var progress = new Progress<double>(p =>
        {
            if (_downloadingProgress)
                SetStatus($"Downloading… {p * 100:0}%");
        });
        try
        {
            string installer = await _updates.DownloadAsync(_pendingUpdate, progress);
            _downloadingProgress = false;
            SetStatus("Installing…");
            _updates.LaunchInstaller(installer);
            ExitApp();
        }
        catch
        {
            _downloadingProgress = false;
            SetStatus("Update failed — retry");
            _updateBusy = false;
        }
    }

    public void ShowAndActivate()
    {
        // Snapshots were skipped while hidden — show current data immediately
        if (_pump != null)
            _vm.Apply(_pump.Current);
        // A settings page left open across hide-to-tray shows stale control
        // state (and would commit it back on the next interaction)
        if (SettingsOverlay.IsVisible)
            PopulateSettings();
        Show();
        WindowState = WindowState.Normal;
        Activate();
        // Brief Topmost flip to force foreground focus on Windows
        Topmost = true;
        Topmost = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_pump != null)
            _pump.SnapshotPublished -= OnSnapshot;
        base.OnClosed(e);
    }
}
