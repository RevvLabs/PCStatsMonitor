using LibreHardwareMonitor.Hardware;
using PCStatsMonitor.Core;
using PCStatsMonitor.Providers.Lhm;
using Xunit;

namespace PCStatsMonitor.Providers.Lhm.Tests;

public class LhmSensorMapTests
{
    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Package", MetricKind.CpuTempPackage)]
    [InlineData(HardwareType.Cpu, SensorType.Load, "CPU Total",           MetricKind.CpuLoad)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "CPU Package",        MetricKind.CpuPower)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "PPT",                MetricKind.CpuPower)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "CPU PPT",            MetricKind.CpuPower)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "D3D 3D",        MetricKind.GpuLoad)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "GPU Core",      MetricKind.GpuLoad)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU Core",  MetricKind.GpuTempCore)]
    [InlineData(HardwareType.GpuAmd, SensorType.Load, "GPU Core",         MetricKind.GpuLoad)]
    [InlineData(HardwareType.GpuAmd, SensorType.Load, "D3D 3D",          MetricKind.GpuLoad)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU Package",     MetricKind.GpuPower)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU Board",       MetricKind.GpuPower)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU Chip",        MetricKind.GpuPower)]
    [InlineData(HardwareType.GpuAmd, SensorType.Fan, "GPU Fan",           MetricKind.GpuFanRpm)]
    [InlineData(HardwareType.GpuAmd, SensorType.Fan, "GPU Fan 2",         MetricKind.GpuFanRpm)]
    [InlineData(HardwareType.Memory, SensorType.Data, "Memory Used",      MetricKind.RamUsedBytes)]
    [InlineData(HardwareType.Storage, SensorType.Temperature, "Temperature", MetricKind.StorageTempC)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "CPU Fan",          MetricKind.CpuFanRpm)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "Fan #1",           MetricKind.CpuFanRpm)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "Fan1",             MetricKind.CpuFanRpm)]
    [InlineData(HardwareType.Motherboard, SensorType.Fan, "Fan 1",        MetricKind.CpuFanRpm)]
    [InlineData(HardwareType.Motherboard, SensorType.Fan, "CPU Fan 1",    MetricKind.CpuFanRpm)]
    // AMD names as emitted by LHM 0.9.7-pre705 (Amd17Cpu.cs / AmdGpu.cs)
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Core (Tctl/Tdie)", MetricKind.CpuTempPackage)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Core (Tdie)",  MetricKind.CpuTempPackage)]
    [InlineData(HardwareType.Cpu, SensorType.Clock, "Core #1",            MetricKind.CpuClock)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "Package",            MetricKind.CpuPower)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU Core",  MetricKind.GpuTempCore)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU Hot Spot", MetricKind.GpuTempCore)]
    [InlineData(HardwareType.GpuAmd, SensorType.Clock, "GPU Core",        MetricKind.GpuClock)]
    [InlineData(HardwareType.GpuAmd, SensorType.Power, "GPU Package",     MetricKind.GpuPower)]
    public void KnownSensors_MapCorrectly(HardwareType hw, SensorType st, string name, MetricKind expected)
    {
        bool found = LhmSensorMap.TryGetMetric(hw, st, name, out var kind);
        Assert.True(found, $"Sensor not mapped: {hw}/{st}/{name}");
        Assert.Equal(expected, kind);
    }

    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Warning")]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Hot Spot")]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Core (Tctl)")] // offset control value, not a temperature
    [InlineData(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Hot Spot")]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "D3D Video Decode")]
    public void UnknownOrExcludedSensors_NotMapped(HardwareType hw, SensorType st, string name)
    {
        bool found = LhmSensorMap.TryGetMetric(hw, st, name, out _);
        Assert.False(found, $"Should not be mapped: {hw}/{st}/{name}");
    }
}
