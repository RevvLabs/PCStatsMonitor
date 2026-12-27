using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using PCStatsMonitor.Core;

namespace PCStatsMonitor.Providers.Lhm;

/// <summary>
/// Wraps LibreHardwareMonitor's Computer class. Must run on a single thread — LHM is not thread-safe.
///
/// Key design decisions:
/// - hardware.Update() is called per hardware type only when their cadence group is due.
/// - Sensor readings are cached in a local Dictionary after each Update; TryRead is lock-free.
/// - Sensor → MetricKind binding is built once at startup from LhmSensorMap (no runtime string.Contains).
/// - RAM "Available" is stored separately to compute total = used + available.
/// </summary>
public sealed class LhmSensorProvider : ISensorProvider
{
    private readonly ILogger<LhmSensorProvider> _log;
    private Computer? _computer;
    private IReadOnlyList<IHardware> _hardware = [];

    // Sensor count per AMD device at the last binding pass — see AmdSensorsChanged
    private readonly Dictionary<IHardware, int> _amdSensorCounts = new();

    // Cached readings — written only from the pump thread, read from TryRead (also pump thread).
    private readonly Dictionary<MetricKind, double> _cache = new();

    // Sensor bindings resolved at startup
    private readonly List<(IHardware Hardware, ISensor Sensor, MetricKind Kind, bool IsRamAvailable)> _bindings = new();

    // Hardware partitioned by cadence group for selective Update() calls
    private readonly Dictionary<MetricGroup, List<IHardware>> _hardwareByGroup = new();

    // Available RAM (GB) stored separately so total = used + available
    private double _ramAvailableGb;

    // Kinds where several sensors are bound in priority order and the first
    // non-zero reading wins per refresh (e.g. Arrow Lake "CPU Package" power reads 0;
    // "CPU Cores" / "CPU Platform" act as live fallbacks).
    private static readonly HashSet<MetricKind> MultiBindKinds = new() { MetricKind.CpuPower, MetricKind.GpuPower };

    // Identity strings
    private string _cpuName = "Unknown CPU";
    private string _gpuName = "Unknown GPU";
    private string _moboName = "Unknown Motherboard";

    public ProviderCapabilities Capabilities { get; } = new()
    {
        Name = "LibreHardwareMonitor",
        IsThreadSafe = false,
        SupportedMetrics = new HashSet<MetricKind>((MetricKind[])Enum.GetValues(typeof(MetricKind)))
    };

    public LhmSensorProvider(ILogger<LhmSensorProvider> log) => _log = log;

    public ValueTask InitializeAsync(CancellationToken ct)
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = true,
        };
        _computer.Open();

        // Do one full update to discover sensors
        foreach (var hw in _computer.Hardware)
        {
            hw.Update();
            foreach (var sub in hw.SubHardware)
                sub.Update();
        }

        Attach(_computer.Hardware.ToList());
        return ValueTask.CompletedTask;
    }

    /// <summary>Binds sensors on already-updated hardware. Separate from InitializeAsync
    /// so tests can supply fake hardware.</summary>
    internal void Attach(IReadOnlyList<IHardware> hardware)
    {
        _hardware = hardware;
        BuildBindings();
    }

    private static bool IsAmdCpu(IHardware hw) =>
        hw.HardwareType == HardwareType.Cpu
        && hw.Identifier.ToString().StartsWith("/amdcpu", StringComparison.Ordinal);

    private static bool IsAmd(IHardware hw) => hw.HardwareType == HardwareType.GpuAmd || IsAmdCpu(hw);

    /// <summary>
    /// Discrete GPUs first, then Radeon graphics built into a Ryzen, then Intel graphics.
    /// Integrated Radeons are named "AMD Radeon(TM) Graphics", "AMD Radeon 780M Graphics", etc.
    /// </summary>
    private static int BindingRank(IHardware hw) => hw.HardwareType switch
    {
        HardwareType.GpuIntel => 2,
        HardwareType.GpuAmd when hw.Name.TrimEnd().EndsWith("Graphics", StringComparison.OrdinalIgnoreCase) => 1,
        _ => 0,
    };

    /// <summary>
    /// LHM's AMD classes only add a sensor once it first returns data (Radeon telemetry starts
    /// asynchronously; Ryzen temperature needs the shared PCI mutex), so sensors can appear
    /// after the initial binding pass.
    /// </summary>
    private bool AmdSensorsChanged() =>
        _amdSensorCounts.Any(entry => entry.Key.Sensors.Length != entry.Value);

    private void BuildBindings()
    {
        _bindings.Clear();
        _amdSensorCounts.Clear();

        // Initialise group buckets
        foreach (MetricGroup g in Enum.GetValues(typeof(MetricGroup)))
            _hardwareByGroup[g] = new List<IHardware>();

        // First-seen wins per MetricKind — matches priority order in LhmSensorMap
        var seen = new HashSet<MetricKind>();

        void ProcessHardware(IHardware hw, MetricGroup group)
        {
            bool addedToGroup = false;

            foreach (var sensor in hw.Sensors)
            {
                if (!LhmSensorMap.TryGetMetric(hw.HardwareType, sensor.SensorType, sensor.Name, out var kind))
                {
                    _log.LogDebug("Skipped: {HwType}/{HwName} | {SensorType} | \"{SensorName}\"", hw.HardwareType, hw.Name, sensor.SensorType, sensor.Name);
                    continue;
                }

                // Explicit override:
                // 1. If we already bound GpuLoad, but this sensor is D3D 3D (which accurately reflects Windows Task Manager load), replace it!
                // 2. If we already bound CpuFanRpm to a generic Fan #, but this sensor is explicitly named CPU, replace it!
                // 3. If we already bound CpuTempPackage, prefer "Core (Tdie)"/"Core (Tctl/Tdie)" (AMD Ryzen authoritative junction temp)
                //    over "CPU Package", but allow "CPU Package" on Intel where Tdie doesn't exist.
                if (seen.Contains(kind))
                {
                    // Only override a binding already owned by THIS hardware — on multi-GPU
                    // systems (discrete + integrated) "seen" is global, so without this check
                    // whichever GPU happens to enumerate last would steal GpuLoad from the
                    // GPU that's actually meant to win (see BuildHardwareOrder).
                    bool sameHwBound = _bindings.Any(b => b.Hardware == hw && b.Kind == kind);

                    if (sameHwBound && kind == MetricKind.GpuLoad && sensor.Name.Equals("D3D 3D", StringComparison.OrdinalIgnoreCase))
                    {
                        _bindings.RemoveAll(b => b.Hardware == hw && b.Kind == MetricKind.GpuLoad);
                        _log.LogDebug("Overriding GpuLoad binding with higher-priority D3D 3D sensor");
                    }
                    else if (sameHwBound && kind == MetricKind.CpuFanRpm && sensor.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                    {
                        _bindings.RemoveAll(b => b.Hardware == hw && b.Kind == MetricKind.CpuFanRpm);
                        _log.LogDebug("Overriding CpuFanRpm generic binding with explicit CPU fan sensor");
                    }
                    else if (sameHwBound && kind == MetricKind.CpuTempPackage)
                    {
                        bool isTdie = sensor.Name.Equals("Core (Tdie)", StringComparison.OrdinalIgnoreCase)
                                   || sensor.Name.Equals("Core (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase);
                        bool isCpuPackage = sensor.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase);
                        bool existingIsTdie = _bindings.Any(b => b.Hardware == hw && b.Kind == MetricKind.CpuTempPackage
                            && (b.Sensor.Name.Equals("Core (Tdie)", StringComparison.OrdinalIgnoreCase)
                             || b.Sensor.Name.Equals("Core (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase)));

                        if (isTdie)
                        {
                            _bindings.RemoveAll(b => b.Hardware == hw && b.Kind == MetricKind.CpuTempPackage);
                            _log.LogDebug("Overriding CpuTempPackage binding with AMD Tdie sensor");
                        }
                        else if (isCpuPackage && !existingIsTdie)
                        {
                            _bindings.RemoveAll(b => b.Hardware == hw && b.Kind == MetricKind.CpuTempPackage);
                            _log.LogDebug("Overriding CpuTempPackage binding with canonical CPU Package sensor");
                        }
                        else
                        {
                            continue;
                        }
                    }
                    else if (sameHwBound && kind == MetricKind.GpuTempCore && hw.HardwareType == HardwareType.GpuAmd
                             && sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                    {
                        _bindings.RemoveAll(b => b.Hardware == hw && b.Kind == MetricKind.GpuTempCore);
                        _log.LogDebug("Overriding GpuTempCore hot spot binding with GPU Core sensor");
                    }
                    else
                    {
                        continue;
                    }
                }

                bool isRamAvailable = kind == MetricKind.RamTotalBytes;
                _bindings.Add((hw, sensor, kind, isRamAvailable));

                // Multi-bind kinds keep collecting sensors in enumeration order;
                // Refresh picks the first non-zero reading.
                if (!isRamAvailable && !MultiBindKinds.Contains(kind))
                    seen.Add(kind);

                if (!addedToGroup)
                {
                    _hardwareByGroup[group].Add(hw);
                    addedToGroup = true;
                }

                _log.LogDebug("Bound: {HwName}/{SensorName} → {Kind}", hw.Name, sensor.Name, kind);
            }

            if (IsAmd(hw))
            {
                _amdSensorCounts[hw] = hw.Sensors.Length;
                // Keep polling even with nothing bound yet, so late sensors can show up
                if (!addedToGroup)
                    _hardwareByGroup[group].Add(hw);
            }
        }

        // Process integrated GPUs last so a discrete GPU (Nvidia/Amd), if present,
        // always wins the first-seen GpuLoad/GpuTempCore/etc. bindings regardless of
        // whatever order LHM happens to enumerate adapters in on a given machine.
        var orderedHardware = _hardware.OrderBy(BindingRank);

        foreach (var hw in orderedHardware)
        {
            MetricGroup group = hw.HardwareType switch
            {
                HardwareType.Cpu                                              => MetricGroup.Fast,
                HardwareType.GpuNvidia or HardwareType.GpuAmd
                    or HardwareType.GpuIntel                                  => MetricGroup.Fast,
                HardwareType.Memory                                           => MetricGroup.Slow,
                HardwareType.Storage                                          => MetricGroup.Slow,
                HardwareType.Motherboard or HardwareType.SuperIO             => MetricGroup.Medium,
                _                                                             => MetricGroup.Idle,
            };

            // Capture names
            if (hw.HardwareType == HardwareType.Cpu && _cpuName == "Unknown CPU")
                _cpuName = hw.Name;
            if (LhmSensorMap.GpuTypes.Contains(hw.HardwareType) && _gpuName == "Unknown GPU")
                _gpuName = hw.Name;
            if (hw.HardwareType == HardwareType.Motherboard && _moboName == "Unknown Motherboard")
                _moboName = hw.Name;

            ProcessHardware(hw, group);

            foreach (var sub in hw.SubHardware)
                ProcessHardware(sub, group);
        }

        _log.LogInformation("LHM: {Count} sensor bindings established", _bindings.Count);
    }

    public void Refresh(MetricGroup group)
    {
        // Update only hardware whose cadence group matches
        if (!_hardwareByGroup.TryGetValue(group, out var hardwareList)) return;

        foreach (var hw in hardwareList)
        {
            hw.Update();
            foreach (var sub in hw.SubHardware)
                sub.Update();
        }

        if (AmdSensorsChanged())
            BuildBindings();

        // Read bound sensors into cache.
        // For multi-bind kinds the first non-zero reading (in binding/priority order) wins.
        var multiBindWritten = new HashSet<MetricKind>();
        foreach (var (hardware, sensor, kind, isRamAvailable) in _bindings)
        {
            if (!sensor.Value.HasValue) continue;
            double val = sensor.Value.Value;

            // When the PawnIO driver is missing or a register read fails, LHM's Ryzen code
            // publishes 0 (or NaN) instead of null. Drop it so the PDH/WMI fallbacks are used.
            if (kind is MetricKind.CpuTempPackage or MetricKind.CpuClock
                && IsAmdCpu(hardware) && !(double.IsFinite(val) && val > 0))
            {
                _cache.Remove(kind);
                continue;
            }

            if (isRamAvailable)
            {
                // "Memory Available" is stored in GB; remember it to compute total
                _ramAvailableGb = val;
                continue;
            }

            if (MultiBindKinds.Contains(kind))
            {
                if (val > 0 && multiBindWritten.Add(kind))
                    _cache[kind] = val;
                continue;
            }

            // Convert units where needed
            val = kind switch
            {
                // LHM Data sensors are in GB (2^30); convert to bytes for uniformity
                MetricKind.RamUsedBytes     => val * 1_073_741_824.0,
                // VRAM SmallData is in MB; convert to bytes
                MetricKind.GpuMemUsedBytes  => val * 1_048_576.0,
                _ => val,
            };

            _cache[kind] = val;
        }

        // Compute RamTotalBytes = used + available (both in GB from LHM, so convert together)
        if (_ramAvailableGb > 0 && _cache.TryGetValue(MetricKind.RamUsedBytes, out double usedBytes))
        {
            double totalBytes = usedBytes + _ramAvailableGb * 1_073_741_824.0;
            _cache[MetricKind.RamTotalBytes] = totalBytes;
        }
    }

    public bool TryRead(MetricKind kind, out double value) => _cache.TryGetValue(kind, out value);

    public HardwareIdentity? ResolveIdentity(string domain) => domain switch
    {
        "CPU"        => new HardwareIdentity("CPU",        "CPU",     _cpuName),
        "GPU"        => new HardwareIdentity("GPU",        "GPU",     _gpuName),
        "Memory"     => new HardwareIdentity("Memory",     "System",  "System Memory"),
        "Storage"    => new HardwareIdentity("Storage",    "Storage", "NVMe Drive"),
        "Motherboard"=> new HardwareIdentity("Motherboard","",  _moboName),
        _            => null,
    };

    public ValueTask DisposeAsync()
    {
        try { _computer?.Close(); } catch { /* LHM may throw on close */ }
        return ValueTask.CompletedTask;
    }
}
