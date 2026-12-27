using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCStatsMonitor.App.Bootstrapping;

public enum CloseBehavior
{
    /// <summary>No preference stored yet — prompt the user on close.</summary>
    Ask,
    MinimizeToTray,
    Exit,
}

public enum OverlaySize
{
    Small,
    Medium,
    Large,
}

public enum OverlayCorner
{
    Pill,
    Rounded,
    Rectangle,
}

public enum OverlayBackground
{
    Dark,
    Black,
    Slate,
    /// <summary>No plate at all — floating text, NVIDIA-overlay style.</summary>
    Invisible,
}

public enum OverlayPosition
{
    TopRight,
    TopCenter,
    TopLeft,
    // Bottom rows dock just above the taskbar (positions use the working area,
    // which excludes it)
    BottomRight,
    BottomCenter,
    BottomLeft,
}

/// <summary>
/// User preferences persisted as JSON under %LocalAppData%\PCStatsMonitor.
/// The uninstaller already removes that directory, so no extra cleanup is needed.
/// </summary>
public sealed class AppSettings
{
    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.Ask;

    /// <summary>Desktop HUD overlay (click-through pill) on/off.</summary>
    public bool ShowOverlay { get; set; }

    /// <summary>Screen corner the overlay pill docks to.</summary>
    public OverlayPosition OverlayPosition { get; set; } = OverlayPosition.TopRight;

    /// <summary>Overlay pill scale.</summary>
    public OverlaySize OverlaySize { get; set; } = OverlaySize.Medium;

    // Which metric groups the overlay pill shows
    public bool OverlayShowCpu { get; set; } = true;
    public bool OverlayShowGpu { get; set; } = true;
    public bool OverlayShowRam { get; set; } = true;
    public bool OverlayShowDisk { get; set; }

    /// <summary>Append temperatures to load values (e.g. "7% · 45°C").</summary>
    public bool OverlayShowTemps { get; set; } = true;

    /// <summary>Base font size of overlay values; labels scale down from it.</summary>
    public double OverlayFontSize { get; set; } = 10.5;

    public OverlayCorner OverlayCorner { get; set; } = OverlayCorner.Pill;
    public OverlayBackground OverlayBackground { get; set; } = OverlayBackground.Dark;

    /// <summary>Plate opacity 0–1; 0 hides the plate entirely (same as Invisible).</summary>
    public double OverlayOpacity { get; set; } = 0.9;

    /// <summary>Pixel gap from the top/bottom screen edge (whichever the position docks to).</summary>
    public int OverlayOffsetY { get; set; } = 16;

    /// <summary>Pixel gap from the left/right screen edge; ignored for center positions.</summary>
    public int OverlayOffsetX { get; set; } = 16;

    /// <summary>Which monitor the overlay docks to — index into the screen list
    /// (0 = first/primary). Out-of-range (monitor unplugged) falls back to primary.
    /// Lets multi-monitor users park the HUD on an external display.</summary>
    public int OverlayMonitorIndex { get; set; }

    /// <summary>Kills all animations (gauge spring, glow pass) for weak machines.</summary>
    public bool PotatoMode { get; set; }

    /// <summary>Display page: one slider drives brightness/contrast on every monitor.
    /// The values themselves live in the monitors (DDC/CI), not here.</summary>
    public bool LinkDisplays { get; set; }

    /// <summary>Single-tone theme: accent colors collapse to neutral gray.</summary>
    public bool Monotone { get; set; }

    /// <summary>Overlay shows metric icons instead of CPU/GPU/RAM/DISK words.</summary>
    public bool OverlayIcons { get; set; }

    /// <summary>FPS readout of the foreground game (ETW present telemetry;
    /// needs the app's admin rights, costs a trace session while enabled).
    /// On by default — users who don't want the cost untick it.</summary>
    public bool OverlayShowFps { get; set; } = true;

    /// <summary>Index into the overlay font list (Inter, Segoe UI, Consolas,
    /// Bahnschrift, Arial, Cascadia Mono, Verdana).</summary>
    public int OverlayFontIndex { get; set; }

    /// <summary>Launch automatically at Windows logon. Toggles the (already
    /// installed, RunLevel=Highest) launcher task's logon trigger — the installer
    /// creates it disabled, so this defaults to off. See <c>StartupTask</c>.</summary>
    public bool StartWithWindows { get; set; }
    /// <summary>Unit for every temperature shown (dashboard and overlay). Sensors stay Celsius.</summary>
    public PCStatsMonitor.Core.TemperatureUnit TemperatureUnit { get; set; } = PCStatsMonitor.Core.TemperatureUnit.Celsius;

    /// <summary>Global shortcuts as text ("Ctrl+Alt+P"); empty = off. Parsed by HotkeyGesture.</summary>
    public string HotkeyDashboard { get; set; } = "Ctrl+Alt+P";
    public string HotkeySettings { get; set; } = "Ctrl+Alt+S";
    public string HotkeyOverlay { get; set; } = "Alt+M";

    public IReadOnlyDictionary<HotkeyAction, PCStatsMonitor.Core.HotkeyGesture?> GetHotkeyBindings() =>
        new Dictionary<HotkeyAction, PCStatsMonitor.Core.HotkeyGesture?>
        {
            [HotkeyAction.OpenDashboard] = PCStatsMonitor.Core.HotkeyGesture.Parse(HotkeyDashboard),
            [HotkeyAction.OpenSettings]  = PCStatsMonitor.Core.HotkeyGesture.Parse(HotkeySettings),
            [HotkeyAction.ToggleOverlay] = PCStatsMonitor.Core.HotkeyGesture.Parse(HotkeyOverlay),
        };

    /// <summary>Compact identity of the current bindings, to skip needless re-registration.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string HotkeyBindingsKey => $"{HotkeyDashboard}|{HotkeySettings}|{HotkeyOverlay}";

    /// <summary>Raised after Save(); used to toggle the tray icon live. Events are
    /// never serialized, so no JsonIgnore is needed.</summary>
    public event Action? Changed;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PCStatsMonitor", "settings.json");

    // Last-known-good copy. Save() rotates the previous settings.json here via an
    // atomic replace, so a torn write (power loss / crash mid-write) or a later
    // corruption can be recovered from instead of silently resetting to defaults.
    private static string LastGoodPath => FilePath + ".bak";

    // The installer's uninstall-first upgrade wipes %LocalAppData%\PCStatsMonitor,
    // so an in-app update stashes settings in %TEMP% and Load() restores them on
    // the first start of the new version.
    private static string BackupPath => Path.Combine(
        Path.GetTempPath(), "PCStatsMonitor-settings-backup.json");

    /// <summary>Called by UpdateService right before handing off to the installer.</summary>
    public static void BackupForUpdate()
    {
        try
        {
            if (File.Exists(FilePath))
                File.Copy(FilePath, BackupPath, overwrite: true);
        }
        catch
        {
            // Losing settings across an update is annoying but never blocks it.
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath) && File.Exists(BackupPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(BackupPath, FilePath);
                File.Delete(BackupPath);
            }
        }
        catch
        {
            // Restore is best-effort; fall through to a normal load.
        }
        // Primary file first; on corruption fall back to the last-good backup
        // before giving up and resetting — a transient bad write shouldn't wipe
        // the user's real preferences.
        return TryRead(FilePath) ?? TryRead(LastGoodPath) ?? new AppSettings();
    }

    private static AppSettings? TryRead(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            // Corrupt or unreadable — caller falls through to the next source.
        }
        return null;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string json = JsonSerializer.Serialize(this, JsonOptions);

            // Write to a temp file, then atomically swap it into place so a crash
            // mid-write can never leave a half-written settings.json. File.Replace
            // also rotates the previous good copy to LastGoodPath in one operation.
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(FilePath))
                File.Replace(tmp, FilePath, LastGoodPath, ignoreMetadataErrors: true);
            else
                File.Move(tmp, FilePath);
        }
        catch
        {
            // Failing to persist is non-fatal; the in-memory value still applies this session.
        }
        Changed?.Invoke();
    }
}
