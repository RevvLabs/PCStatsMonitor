using PCStatsMonitor.Core;
using Xunit;

namespace PCStatsMonitor.Core.Tests;

public class DriveLabelTests
{
    [Theory]
    [InlineData("WD Blue SN5100 500GB", "WD Blue SN5100 500 GB")]
    [InlineData("Samsung SSD 980 PRO 1TB", "Samsung SSD 980 PRO 1 TB")]
    [InlineData("Crucial 1.5TB", "Crucial 1.5 TB")]
    [InlineData("Seagate 2 TB", "Seagate 2 TB")]   // already spaced: unchanged
    [InlineData("KINGSTON SA400S37240G", "KINGSTON SA400S37240G")] // part number, not a size
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void FormatModel_spaces_capacity_units(string? model, string expected)
    {
        Assert.Equal(expected, DriveLabel.FormatModel(model));
    }

    [Theory]
    [InlineData("C:", new[] { "C" })]
    [InlineData("D: E:", new[] { "D", "E" })]
    [InlineData(" f:  g:\\ ", new[] { "F", "G" })]
    [InlineData("", new string[0])]
    [InlineData(null, new string[0])]
    public void Letters_one_entry_per_partition_without_colons(string? volumes, string[] expected)
    {
        Assert.Equal(expected, DriveLabel.Letters(volumes));
    }
}
