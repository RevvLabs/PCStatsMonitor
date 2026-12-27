using PCStatsMonitor.Core;
using Xunit;

namespace PCStatsMonitor.Core.Tests;

public class DisplayAdjustmentTests
{
    [Theory]
    [InlineData(-10, 0)]
    [InlineData(0, 0)]
    [InlineData(42, 42)]
    [InlineData(101, 100)]
    [InlineData(250, 100)]
    public void ClampPercent_keeps_value_in_range(int input, int expected)
    {
        Assert.Equal(expected, DisplayAdjustment.ClampPercent(input));
    }

    [Theory]
    [InlineData(50u, 100u, 50)]
    [InlineData(32u, 64u, 50)]
    [InlineData(255u, 255u, 100)]
    [InlineData(300u, 100u, 100)] // monitor reporting current > max clamps
    [InlineData(10u, 0u, 0)]      // bogus zero max never divides by zero
    public void ToPercent_scales_vcp_range(uint current, uint max, int expected)
    {
        Assert.Equal(expected, DisplayAdjustment.ToPercent(current, max));
    }

    [Theory]
    [InlineData(50, 100u, 50u)]
    [InlineData(50, 64u, 32u)]
    [InlineData(100, 255u, 255u)]
    [InlineData(150, 100u, 100u)]
    [InlineData(-5, 100u, 0u)]
    public void FromPercent_scales_back_to_vcp_range(int percent, uint max, uint expected)
    {
        Assert.Equal(expected, DisplayAdjustment.FromPercent(percent, max));
    }

    [Fact]
    public void BuildMonitorLabel_prefers_friendly_name_and_falls_back_safely()
    {
        Assert.Equal("Dell U2720Q", DisplayAdjustment.BuildMonitorLabel("\\\\.\\DISPLAY1", "Dell U2720Q", 0));
        Assert.Equal("\\\\.\\DISPLAY2", DisplayAdjustment.BuildMonitorLabel("\\\\.\\DISPLAY2", null, 1));
        Assert.Equal("Display 3", DisplayAdjustment.BuildMonitorLabel(null, null, 2));
    }
}
