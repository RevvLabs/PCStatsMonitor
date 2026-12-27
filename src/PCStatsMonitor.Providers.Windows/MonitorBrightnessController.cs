using System.Management;
using System.Runtime.InteropServices;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.Providers.Windows;

/// <summary>Display identity without touching DDC/CI: cheap enough for UI labels.
/// Bounds are physical desktop pixels (matches Avalonia's Screen.Bounds).</summary>
public sealed record MonitorIdentity(
    string DeviceName, string DisplayName, bool IsInternal,
    int Left, int Top, int Width, int Height);

/// <summary>
/// Hardware brightness/contrast control, the same approach Monitorian uses:
/// external monitors through DDC/CI (dxva2 VCP codes 0x10 brightness, 0x12 contrast),
/// built-in laptop panels through WMI (WmiMonitorBrightnessMethods, brightness only).
/// Values live in the monitor itself — nothing is persisted or reapplied by the app.
/// </summary>
public static class MonitorBrightnessController
{
    /// <summary>Fast: enumerates displays and their friendly names. No DDC traffic.</summary>
    public static IReadOnlyList<MonitorIdentity> GetIdentities()
    {
        var targets = DisplayConfig.GetTargetsBySource();
        var result = new List<MonitorIdentity>();
        int index = 0;
        foreach (var (_, info) in EnumerateMonitors())
        {
            string device = info.szDevice.Trim();
            targets.TryGetValue(device, out var target);
            bool isInternal = target?.IsInternal ?? false;
            string friendly = !string.IsNullOrWhiteSpace(target?.FriendlyName)
                ? target!.FriendlyName
                : isInternal ? "Built-in display" : string.Empty;
            var r = info.rcMonitor;
            result.Add(new MonitorIdentity(device, DisplayAdjustment.BuildMonitorLabel(device, friendly, index),
                isInternal, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            index++;
        }
        return result;
    }

    /// <summary>
    /// Slow (DDC/CI reads take tens of ms per monitor, retried): call off the UI thread.
    /// Caller owns the returned monitors and must dispose them to release DDC handles.
    /// </summary>
    public static IReadOnlyList<ControllableMonitor> Detect()
    {
        var identities = GetIdentities();
        var result = new List<ControllableMonitor>();
        int index = 0;
        foreach (var (hMonitor, _) in EnumerateMonitors())
        {
            if (index >= identities.Count) break;
            var identity = identities[index++];

            if (identity.IsInternal)
            {
                var wmi = WmiBrightness.TryRead();
                if (wmi is not null)
                {
                    result.Add(new ControllableMonitor(identity, IntPtr.Zero, wmi, null));
                    continue;
                }
            }

            foreach (var handle in Dxva2.GetPhysicalHandles(hMonitor))
            {
                int? brightness = Dxva2.ReadPercent(handle, Dxva2.VcpBrightness);
                int? contrast = Dxva2.ReadPercent(handle, Dxva2.VcpContrast);
                result.Add(new ControllableMonitor(identity, handle, brightness, contrast));
            }
        }
        return result;
    }

    private static List<(IntPtr Handle, MONITORINFOEX Info)> EnumerateMonitors()
    {
        var list = new List<(IntPtr, MONITORINFOEX)>();
        bool Callback(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data)
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(hMonitor, ref info))
                list.Add((hMonitor, info));
            return true;
        }
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Callback, IntPtr.Zero);
        return list;
    }

    // ── Win32: monitor enumeration ─────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
}

/// <summary>
/// One controllable display. Writes are coalesced on a background worker: a slider drag
/// produces dozens of values but only the latest is sent, so the UI never blocks on DDC/CI.
/// </summary>
public sealed class ControllableMonitor : IDisposable
{
    private readonly IntPtr _physical;      // DDC/CI handle; Zero for WMI-backed panels
    private readonly WmiBrightness? _wmi;
    private readonly object _gate = new();  // guards pending values / worker state
    private readonly object _io = new();    // serialises handle use against Dispose
    private int? _pendingBrightness, _pendingContrast;
    private bool _workerRunning, _disposed;

    internal ControllableMonitor(MonitorIdentity identity, IntPtr physical, int? brightness, int? contrast)
    {
        Identity = identity;
        _physical = physical;
        Brightness = brightness;
        Contrast = contrast;
    }

    internal ControllableMonitor(MonitorIdentity identity, IntPtr physical, WmiBrightness wmi, int? contrast)
        : this(identity, physical, wmi.CurrentPercent, contrast) => _wmi = wmi;

    public MonitorIdentity Identity { get; }
    public string DisplayName => Identity.DisplayName;
    public bool IsInternal => _wmi is not null || Identity.IsInternal;
    /// <summary>"DDC/CI" or "Internal" — how this display is being driven.</summary>
    public string ConnectionLabel => _wmi is not null ? "Internal" : "DDC/CI";

    /// <summary>Current brightness 0–100, or null when the display doesn't support it.</summary>
    public int? Brightness { get; private set; }
    /// <summary>Current contrast 0–100, or null when the display doesn't support it.</summary>
    public int? Contrast { get; private set; }

    public void SetBrightness(int percent)
    {
        if (Brightness is null) return;
        lock (_gate)
        {
            Brightness = _pendingBrightness = DisplayAdjustment.ClampPercent(percent);
            StartWorker();
        }
    }

    public void SetContrast(int percent)
    {
        if (Contrast is null) return;
        lock (_gate)
        {
            Contrast = _pendingContrast = DisplayAdjustment.ClampPercent(percent);
            StartWorker();
        }
    }

    private void StartWorker()
    {
        if (_workerRunning || _disposed) return;
        _workerRunning = true;
        Task.Run(Drain);
    }

    private void Drain()
    {
        while (true)
        {
            int? brightness, contrast;
            lock (_gate)
            {
                brightness = _pendingBrightness;
                contrast = _pendingContrast;
                _pendingBrightness = _pendingContrast = null;
                if (_disposed || (brightness is null && contrast is null))
                {
                    _workerRunning = false;
                    return;
                }
            }

            lock (_io)
            {
                if (_disposed) continue;
                try
                {
                    if (brightness is int b)
                    {
                        if (_wmi is not null) _wmi.Set(b);
                        else Dxva2.WritePercent(_physical, Dxva2.VcpBrightness, b);
                    }
                    if (contrast is int c && _wmi is null)
                        Dxva2.WritePercent(_physical, Dxva2.VcpContrast, c);
                }
                catch
                {
                    // Best effort: a monitor that drops off the bus mid-drag just stops responding.
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        lock (_io)
        {
            if (_physical != IntPtr.Zero)
                Dxva2.DestroyPhysicalMonitor(_physical);
        }
    }
}

/// <summary>DDC/CI through dxva2.dll Monitor Configuration API.</summary>
internal static class Dxva2
{
    public const byte VcpBrightness = 0x10;
    public const byte VcpContrast = 0x12;

    public static List<IntPtr> GetPhysicalHandles(IntPtr hMonitor)
    {
        var handles = new List<IntPtr>();
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            return handles;
        var monitors = new PHYSICAL_MONITOR[count];
        if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            return handles;
        foreach (var m in monitors)
            if (m.hPhysicalMonitor != IntPtr.Zero)
                handles.Add(m.hPhysicalMonitor);
        return handles;
    }

    /// <summary>Reads a VCP code as 0–100. DDC/CI is flaky on many monitors, so retry briefly.</summary>
    public static int? ReadPercent(IntPtr handle, byte code)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (GetVCPFeatureAndVCPFeatureReply(handle, code, out _, out uint current, out uint max) && max > 0)
                return DisplayAdjustment.ToPercent(current, max);
            Thread.Sleep(40);
        }
        return null;
    }

    public static void WritePercent(IntPtr handle, byte code, int percent)
    {
        // Max is re-read so monitors whose range isn't 0–100 are scaled correctly.
        uint max = 100;
        if (GetVCPFeatureAndVCPFeatureReply(handle, code, out _, out _, out uint reportedMax) && reportedMax > 0)
            max = reportedMax;
        uint value = DisplayAdjustment.FromPercent(percent, max);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (SetVCPFeature(handle, code, value)) return;
            Thread.Sleep(40);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint size, [Out] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    public static extern bool DestroyPhysicalMonitor(IntPtr hMonitor);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte code, out uint type, out uint current, out uint max);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetVCPFeature(IntPtr hMonitor, byte code, uint value);
}

/// <summary>Built-in panel brightness through WMI (root\wmi). Laptops expose no contrast.</summary>
internal sealed class WmiBrightness
{
    private WmiBrightness(int current) => CurrentPercent = current;

    public int CurrentPercent { get; }

    public static WmiBrightness? TryRead()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi",
                "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            foreach (ManagementObject obj in searcher.Get())
                using (obj)
                    return new WmiBrightness(DisplayAdjustment.ClampPercent(Convert.ToInt32(obj["CurrentBrightness"])));
        }
        catch (ManagementException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public void Set(int percent)
    {
        using var searcher = new ManagementObjectSearcher(@"root\wmi",
            "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
        foreach (ManagementObject obj in searcher.Get())
            using (obj)
                obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)DisplayAdjustment.ClampPercent(percent) });
    }
}

/// <summary>QueryDisplayConfig: real monitor names ("DELL U2723QE") and internal-panel detection.</summary>
internal static class DisplayConfig
{
    public sealed record Target(string FriendlyName, bool IsInternal);

    private const uint QdcOnlyActivePaths = 0x2;
    private const uint GetSourceName = 1;
    private const uint GetTargetName = 2;
    private const uint TechInternal = 0x80000000;
    private const uint TechLvds = 6;
    private const uint TechDisplayPortEmbedded = 11;
    private const uint TechUdiEmbedded = 13;

    /// <summary>Keyed by GDI source name (\\.\DISPLAY1), first target wins in clone mode.</summary>
    public static Dictionary<string, Target> GetTargetsBySource()
    {
        var map = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out uint pathCount, out uint modeCount) != 0)
                return map;
            var paths = new PATH_INFO[pathCount];
            var modes = new MODE_INFO[modeCount];
            if (QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                return map;

            for (int i = 0; i < pathCount; i++)
            {
                var path = paths[i];
                var source = new SOURCE_DEVICE_NAME();
                source.header.type = GetSourceName;
                source.header.size = (uint)Marshal.SizeOf<SOURCE_DEVICE_NAME>();
                source.header.adapterId = path.sourceInfo.adapterId;
                source.header.id = path.sourceInfo.id;
                if (DisplayConfigGetDeviceInfo(ref source) != 0) continue;

                var target = new TARGET_DEVICE_NAME();
                target.header.type = GetTargetName;
                target.header.size = (uint)Marshal.SizeOf<TARGET_DEVICE_NAME>();
                target.header.adapterId = path.targetInfo.adapterId;
                target.header.id = path.targetInfo.id;
                if (DisplayConfigGetDeviceInfo(ref target) != 0) continue;

                uint tech = target.outputTechnology;
                bool isInternal = tech is TechInternal or TechLvds or TechDisplayPortEmbedded or TechUdiEmbedded;
                map.TryAdd(source.viewGdiDeviceName, new Target(target.monitorFriendlyDeviceName?.Trim() ?? "", isInternal));
            }
        }
        catch (EntryPointNotFoundException) { }
        return map;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public uint refreshNumerator;
        public uint refreshDenominator;
        public uint scanLineOrdering;
        public int targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PATH_INFO { public PATH_SOURCE_INFO sourceInfo; public PATH_TARGET_INFO targetInfo; public uint flags; }

    // 64 bytes: type/id/adapter header + 48-byte union (unused here, only sized correctly)
    [StructLayout(LayoutKind.Sequential)]
    private struct MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        public ulong u0, u1, u2, u3, u4, u5;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_INFO_HEADER { public uint type; public uint size; public LUID adapterId; public uint id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SOURCE_DEVICE_NAME
    {
        public DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TARGET_DEVICE_NAME
    {
        public DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PATH_INFO[] paths,
        ref uint modeCount, [Out] MODE_INFO[] modes, IntPtr topologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SOURCE_DEVICE_NAME info);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TARGET_DEVICE_NAME info);
}
