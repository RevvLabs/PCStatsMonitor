using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging.Abstractions;
using PCStatsMonitor.Core;
using PCStatsMonitor.Providers.Lhm;
using Xunit;

namespace PCStatsMonitor.Providers.Lhm.Tests;

/// <summary>Binding behaviour on AMD hardware, using fakes shaped like LHM's own classes.</summary>
public class LhmSensorProviderAmdTests
{
    private static LhmSensorProvider Attach(params IHardware[] hardware)
    {
        var provider = new LhmSensorProvider(NullLogger<LhmSensorProvider>.Instance);
        provider.Attach(hardware);
        return provider;
    }

    private static FakeHardware Ryzen(params FakeSensor[] sensors) =>
        new(HardwareType.Cpu, "AMD Ryzen 7 7800X3D", new Identifier("amdcpu", "0"), sensors);

    private static FakeHardware Radeon(string name, params FakeSensor[] sensors) =>
        new(HardwareType.GpuAmd, name, new Identifier("gpu-amd", "0"), sensors);

    private static void AssertReads(LhmSensorProvider provider, MetricKind kind, double expected)
    {
        Assert.True(provider.TryRead(kind, out double value), $"{kind} has no reading");
        Assert.Equal(expected, value, 3);
    }

    [Fact]
    public void Ryzen_TemperatureAndClock_AreRead()
    {
        var provider = Attach(Ryzen(
            new("Core #1", SensorType.Clock, 4850),
            new("Core (Tctl/Tdie)", SensorType.Temperature, 61.5f)));

        provider.Refresh(MetricGroup.Fast);

        AssertReads(provider, MetricKind.CpuTempPackage, 61.5);
        AssertReads(provider, MetricKind.CpuClock, 4850);
    }

    [Fact]
    public void Ryzen_WithTctlOffset_UsesTdie()
    {
        var provider = Attach(Ryzen(
            new("Core (Tctl)", SensorType.Temperature, 70),
            new("Core (Tdie)", SensorType.Temperature, 50)));

        provider.Refresh(MetricGroup.Fast);

        AssertReads(provider, MetricKind.CpuTempPackage, 50);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-49f)]
    [InlineData(float.NaN)]
    public void Ryzen_FailedReads_AreDroppedSoFallbackProvidersWin(float failed)
    {
        var temp = new FakeSensor("Core (Tctl/Tdie)", SensorType.Temperature, 55);
        var clock = new FakeSensor("Core #1", SensorType.Clock, 4000);
        var provider = Attach(Ryzen(temp, clock));
        provider.Refresh(MetricGroup.Fast);
        AssertReads(provider, MetricKind.CpuTempPackage, 55);

        temp.Value = failed;
        clock.Value = failed;
        provider.Refresh(MetricGroup.Fast);

        Assert.False(provider.TryRead(MetricKind.CpuTempPackage, out _));
        Assert.False(provider.TryRead(MetricKind.CpuClock, out _));
    }

    [Fact]
    public void Ryzen_TemperatureAppearingAfterStartup_IsBound()
    {
        var cpu = Ryzen(new FakeSensor("Core #1", SensorType.Clock, 4000));
        var provider = Attach(cpu);

        cpu.Add(new("Core (Tctl/Tdie)", SensorType.Temperature, 48));
        provider.Refresh(MetricGroup.Fast);

        AssertReads(provider, MetricKind.CpuTempPackage, 48);
    }

    [Fact]
    public void Radeon_SensorsAppearingAfterStartup_AreBound()
    {
        var gpu = Radeon("AMD Radeon RX 7800 XT"); // nothing active at startup
        var provider = Attach(gpu);

        gpu.Add(new("GPU Core", SensorType.Clock, 2400));
        gpu.Add(new("GPU Core", SensorType.Temperature, 57));
        provider.Refresh(MetricGroup.Fast);

        AssertReads(provider, MetricKind.GpuClock, 2400);
        AssertReads(provider, MetricKind.GpuTempCore, 57);
    }

    [Fact]
    public void Radeon_HotSpot_IsUsedOnlyWithoutCoreTemperature()
    {
        var gpu = Radeon("AMD Radeon RX 7800 XT", new FakeSensor("GPU Hot Spot", SensorType.Temperature, 80));
        var provider = Attach(gpu);
        provider.Refresh(MetricGroup.Fast);
        AssertReads(provider, MetricKind.GpuTempCore, 80);

        gpu.Add(new("GPU Core", SensorType.Temperature, 60));
        provider.Refresh(MetricGroup.Fast);
        AssertReads(provider, MetricKind.GpuTempCore, 60);
    }

    [Fact]
    public void DiscreteRadeon_WinsOverRyzenIntegratedGraphics()
    {
        var provider = Attach(
            Radeon("AMD Radeon(TM) Graphics", new FakeSensor("GPU Core", SensorType.Temperature, 40)),
            Radeon("AMD Radeon RX 7800 XT", new FakeSensor("GPU Core", SensorType.Temperature, 65)));

        provider.Refresh(MetricGroup.Fast);

        AssertReads(provider, MetricKind.GpuTempCore, 65);
        Assert.Equal("AMD Radeon RX 7800 XT", provider.ResolveIdentity("GPU")!.Model);
    }

    [Fact]
    public void IntelCpuAndNvidiaGpu_AreUnchanged()
    {
        var provider = Attach(
            new FakeHardware(HardwareType.Cpu, "Intel Core Ultra 5 225F", new Identifier("intelcpu", "0"),
                new("Core Max", SensorType.Temperature, 70),
                new("CPU Package", SensorType.Temperature, 0),
                new("P-Core #1", SensorType.Clock, 4900)),
            new FakeHardware(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 5060", new Identifier("gpu-nvidia", "0"),
                new("GPU Core", SensorType.Temperature, 45),
                new("GPU Core", SensorType.Clock, 2500)));

        provider.Refresh(MetricGroup.Fast);

        AssertReads(provider, MetricKind.CpuTempPackage, 0); // zero filtering is AMD-only
        AssertReads(provider, MetricKind.CpuClock, 4900);
        AssertReads(provider, MetricKind.GpuTempCore, 45);
        AssertReads(provider, MetricKind.GpuClock, 2500);
    }

    private sealed class FakeHardware(HardwareType type, string name, Identifier id, params FakeSensor[] sensors) : IHardware
    {
        private readonly List<FakeSensor> _sensors = [.. sensors];

        public void Add(FakeSensor sensor) => _sensors.Add(sensor);

        public HardwareType HardwareType => type;
        public Identifier Identifier => id;
        public string Name { get; set; } = name;
        public IHardware Parent => null!;
        public ISensor[] Sensors => [.. _sensors];
        public IHardware[] SubHardware => [];
        public IDictionary<string, string> Properties => new Dictionary<string, string>();
        public string GetReport() => "";
        public void Update() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
        public event SensorEventHandler SensorAdded { add { } remove { } }
        public event SensorEventHandler SensorRemoved { add { } remove { } }
    }

    private sealed class FakeSensor(string name, SensorType type, float? value) : ISensor
    {
        public string Name { get; set; } = name;
        public SensorType SensorType => type;
        public float? Value { get; set; } = value;

        public IControl Control => null!;
        public IHardware Hardware => null!;
        public Identifier Identifier => new("fake");
        public int Index => 0;
        public bool IsDefaultHidden => false;
        public float? Max => Value;
        public float? Min => Value;
        public IReadOnlyList<IParameter> Parameters => [];
        public IEnumerable<SensorValue> Values => [];
        public TimeSpan ValuesTimeWindow { get; set; }
        public void ResetMin() { }
        public void ResetMax() { }
        public void ClearValues() { }
        public void Accept(IVisitor visitor) { }
        public void Traverse(IVisitor visitor) { }
    }
}
