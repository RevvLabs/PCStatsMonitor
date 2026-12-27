using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PCStatsMonitor.App.Bootstrapping;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.App.Views;

/// <summary>
/// The overlay HUD pill: renders a snapshot and applies every overlay setting.
/// Hosted by <see cref="OverlayWindow"/> (on screen) and by the settings page preview.
/// </summary>
public partial class OverlayPill : UserControl
{
    // Order MUST mirror the SettingOverlayFont items in MainWindow.axaml.
    // Cascadia Mono ships with Windows 11 only — the Consolas fallback covers Win10.
    private static readonly string[] FontOptions =
        { "Inter", "Segoe UI", "Consolas", "Bahnschrift", "Arial", "Cascadia Mono, Consolas", "Verdana", "Tahoma" };

    // Metric identity colors — same validated palette as the dashboard cards
    private static readonly Color FpsColor  = Color.Parse("#ECEDEF");
    private static readonly Color CpuColor  = Color.Parse("#3987E5");
    private static readonly Color GpuColor  = Color.Parse("#D55181");
    private static readonly Color RamColor  = Color.Parse("#199E70");
    private static readonly Color DiskColor = Color.Parse("#C98500");
    private static readonly Color MonoColor = Color.Parse("#C9CBCF");

    private AppSettings? _settings;

    public OverlayPill()
    {
        InitializeComponent();
    }

    /// <summary>Applies visibility, style and scale from settings (live preview safe).</summary>
    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        ApplyVisibility(settings);
        ApplyStyle(settings);
        ApplyScale(settings);
    }

    /// <summary>Renders the latest readings. <paramref name="fps"/> is null when no game is tracked.</summary>
    public void Apply(SensorSnapshot snap, string? fps)
    {
        bool temps = _settings?.OverlayShowTemps ?? true;
        var unit = _settings?.TemperatureUnit ?? TemperatureUnit.Celsius;

        FpsText.Text = string.IsNullOrWhiteSpace(fps) ? "—" : fps;

        SetLoadTemp(CpuText, CpuTemp, snap, MetricKind.CpuLoad, MetricKind.CpuTempPackage, temps, unit);
        SetLoadTemp(GpuText, GpuTemp, snap, MetricKind.GpuLoad, MetricKind.GpuTempCore, temps, unit);
        SetLoadTemp(DiskText, DiskTemp, snap, MetricKind.StorageLoadPct, MetricKind.StorageTempC, temps, unit);

        if (snap.Has(MetricKind.RamUsedBytes))
        {
            double usedGb = snap.Get(MetricKind.RamUsedBytes) / (1024.0 * 1024 * 1024);
            bool hasPct = snap.Has(MetricKind.RamLoadPct);
            RamText.Text = hasPct ? $"{snap.Get(MetricKind.RamLoadPct):0}%" : $"{usedGb:0.0} GB";
            RamUsed.Text = hasPct ? $"{usedGb:0.0} GB" : "";
        }
        else
        {
            RamText.Text = "—";
            RamUsed.Text = "";
        }
        RamUsed.IsVisible = RamUsed.Text.Length > 0;
    }

    private static void SetLoadTemp(TextBlock value, TextBlock temp, SensorSnapshot snap,
                                    MetricKind load, MetricKind tempKind, bool withTemp, TemperatureUnit unit)
    {
        value.Text = snap.Has(load) ? $"{snap.Get(load):0}%" : "—";
        temp.Text = withTemp && snap.Has(tempKind) && snap.Get(tempKind) > 0
            ? TemperatureFormat.Format(snap.Get(tempKind), unit)
            : "";
        temp.IsVisible = temp.Text.Length > 0; // hidden blocks take no spacing
    }

    private void ApplyStyle(AppSettings s)
    {
        double fs = Math.Clamp(s.OverlayFontSize, 8, 20);
        double labelSize = Math.Max(7, fs * 0.76);
        double secondarySize = Math.Max(7.5, fs * 0.9);
        int fontIdx = Math.Clamp(s.OverlayFontIndex, 0, FontOptions.Length - 1);
        var font = FontFamily.Parse(FontOptions[fontIdx] + ", Segoe UI");

        foreach (var t in new[] { FpsText, CpuText, GpuText, RamText, DiskText })
        {
            t.FontSize = fs;
            t.FontFamily = font;
        }
        foreach (var t in new[] { FpsUnit, CpuTemp, GpuTemp, RamUsed, DiskTemp })
        {
            t.FontSize = secondarySize;
            t.FontFamily = font;
        }
        FpsUnit.FontSize = labelSize;

        // Identity: metric word label or vector icon — never both. Both wear the metric color.
        bool icons = s.OverlayIcons;
        bool mono = s.Monotone;
        var labels = new[] { FpsLabel, CpuLabel, GpuLabel, RamLabel, DiskLabel };
        var boxes  = new[] { FpsIconBox, CpuIconBox, GpuIconBox, RamIconBox, DiskIconBox };
        var paths  = new[] { FpsIcon, CpuIcon, GpuIcon, RamIcon, DiskIcon };
        var colors = new[] { FpsColor, CpuColor, GpuColor, RamColor, DiskColor };
        double iconSize = Math.Max(11, fs * 1.2);
        for (int i = 0; i < labels.Length; i++)
        {
            var brush = new SolidColorBrush(mono ? MonoColor : colors[i]);
            labels[i].IsVisible = !icons;
            labels[i].FontFamily = font;
            labels[i].FontSize = labelSize;
            labels[i].Foreground = brush;
            boxes[i].IsVisible = icons;
            boxes[i].Width = iconSize;
            boxes[i].Height = iconSize;
            paths[i].Stroke = brush;
        }
        // With an icon the bare number is ambiguous, so FPS keeps a small unit suffix
        FpsUnit.IsVisible = icons;

        foreach (var sep in new[] { Sep0, Sep1, Sep2, Sep3 })
            sep.Height = Math.Round(fs * 1.1);

        Plate.Padding = new Thickness(Math.Round(fs * 1.15), Math.Round(fs * 0.45));
        Row.Spacing = Math.Round(fs * 0.95);

        Plate.CornerRadius = s.OverlayCorner switch
        {
            OverlayCorner.Rounded   => new CornerRadius(8),
            OverlayCorner.Rectangle => new CornerRadius(0),
            _ => new CornerRadius(99),
        };

        // Background plate: preset color at chosen opacity, or nothing at all
        if (s.OverlayBackground == OverlayBackground.Invisible)
        {
            Plate.Background = Brushes.Transparent;
            Plate.BorderThickness = new Thickness(0);
        }
        else
        {
            var baseColor = s.OverlayBackground switch
            {
                OverlayBackground.Black => Color.FromRgb(0x00, 0x00, 0x00),
                OverlayBackground.Slate => Color.FromRgb(0x1B, 0x24, 0x30),
                _ => Color.FromRgb(0x0D, 0x0D, 0x0F),
            };
            byte a = (byte)(Math.Clamp(s.OverlayOpacity, 0.0, 1.0) * 255);
            Plate.Background = new SolidColorBrush(Color.FromArgb(a, baseColor.R, baseColor.G, baseColor.B));
            // Near-zero opacity: drop the border too, otherwise an empty outline floats
            Plate.BorderThickness = new Thickness(a < 13 ? 0 : 1);
        }
    }

    private void ApplyVisibility(AppSettings s)
    {
        bool fps = s.OverlayShowFps, cpu = s.OverlayShowCpu, gpu = s.OverlayShowGpu,
             ram = s.OverlayShowRam, disk = s.OverlayShowDisk;

        FpsGroup.IsVisible  = fps;
        CpuGroup.IsVisible  = cpu;
        GpuGroup.IsVisible  = gpu;
        RamGroup.IsVisible  = ram;
        DiskGroup.IsVisible = disk;

        // A separator shows only between two visible groups: before each visible
        // group that has at least one visible group ahead of it.
        Sep0.IsVisible = cpu && fps;
        Sep1.IsVisible = gpu && (fps || cpu);
        Sep2.IsVisible = ram && (fps || cpu || gpu);
        Sep3.IsVisible = disk && (fps || cpu || gpu || ram);
    }

    private void ApplyScale(AppSettings s)
    {
        double k = s.OverlaySize switch
        {
            OverlaySize.Small => 0.8,
            OverlaySize.Large => 1.3,
            _ => 1.0,
        };
        RootScale.LayoutTransform = new ScaleTransform(k, k);
    }
}
