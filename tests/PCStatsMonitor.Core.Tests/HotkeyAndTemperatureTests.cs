using PCStatsMonitor.Core;
using Xunit;

namespace PCStatsMonitor.Core.Tests;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+P", "Ctrl+Alt+P")]
    [InlineData("alt+m", "Alt+M")]
    [InlineData("Shift+Ctrl+S", "Ctrl+Shift+S")] // canonical modifier order
    [InlineData("Win+Alt+7", "Alt+Win+7")]
    [InlineData("F9", "F9")]
    [InlineData("Shift+F12", "Shift+F12")]
    [InlineData("Ctrl+F24", "Ctrl+F24")]
    public void Parse_round_trips_to_canonical_text(string input, string expected)
    {
        var g = HotkeyGesture.Parse(input);
        Assert.NotNull(g);
        Assert.Equal(expected, g!.ToString());
        Assert.Equal(g, HotkeyGesture.Parse(g.ToString()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("P")]           // no modifier: would swallow typing
    [InlineData("Shift+P")]     // Shift+letter is just a capital
    [InlineData("Ctrl+Alt")]    // modifiers only
    [InlineData("Ctrl+P+Q")]    // two keys
    [InlineData("Ctrl+Space")]  // unsupported key
    [InlineData("Ctrl+F25")]
    public void Parse_rejects_empty_or_unsafe(string? input)
    {
        Assert.Null(HotkeyGesture.Parse(input));
    }

    [Fact]
    public void Modifier_flags_match_win32_register_hotkey()
    {
        var g = HotkeyGesture.Parse("Ctrl+Alt+Shift+Win+A")!;
        Assert.Equal(0x1 | 0x2 | 0x4 | 0x8, (int)g.Modifiers);
        Assert.Equal(0x41u, g.VirtualKey);
        Assert.Equal(new[] { "Ctrl", "Alt", "Shift", "Win", "A" }, g.Parts);
    }
}

public class TemperatureFormatTests
{
    [Theory]
    [InlineData(0.0, TemperatureUnit.Celsius, 0, "0°C")]
    [InlineData(41.24, TemperatureUnit.Celsius, 1, "41.2°C")]
    [InlineData(41.24, TemperatureUnit.Fahrenheit, 1, "106°F")] // °F never shows decimals
    [InlineData(100.0, TemperatureUnit.Fahrenheit, 0, "212°F")]
    [InlineData(-40.0, TemperatureUnit.Fahrenheit, 0, "-40°F")]
    public void Format_uses_chosen_unit(double celsius, TemperatureUnit unit, int decimals, string expected)
    {
        Assert.Equal(expected, TemperatureFormat.Format(celsius, unit, decimals));
    }
}
