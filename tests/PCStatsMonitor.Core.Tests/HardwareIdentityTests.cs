using PCStatsMonitor.Core;
using Xunit;

namespace PCStatsMonitor.Core.Tests;

public class HardwareIdentityTests
{
    [Fact]
    public void DisplayName_ReturnsVendorAndModel_WhenBothAreKnown()
    {
        var identity = new HardwareIdentity("Motherboard", "ASUS", "Prime B650-Plus");

        Assert.Equal("ASUS Prime B650-Plus", identity.DisplayName);
    }

    [Fact]
    public void DisplayName_FallsBackToModel_WhenVendorIsUnknown()
    {
        var identity = new HardwareIdentity("Motherboard", "Unknown", "Prime B650-Plus");

        Assert.Equal("Prime B650-Plus", identity.DisplayName);
    }
}
