using System.Globalization;

namespace PCStatsMonitor.Core;

/// <summary>Display unit for temperatures. Sensors always report Celsius.</summary>
public enum TemperatureUnit
{
    Celsius,
    Fahrenheit,
}

public static class TemperatureFormat
{
    public static double Convert(double celsius, TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit ? celsius * 9.0 / 5.0 + 32.0 : celsius;

    /// <summary>Formats a Celsius reading in the chosen unit, e.g. "41.2°C" or "106°F".
    /// Fahrenheit never shows decimals: its finer scale makes them noise.</summary>
    public static string Format(double celsius, TemperatureUnit unit, int celsiusDecimals = 0)
    {
        double value = Convert(celsius, unit);
        int decimals = unit == TemperatureUnit.Fahrenheit ? 0 : celsiusDecimals;
        string number = value.ToString("F" + decimals, CultureInfo.InvariantCulture);
        return unit == TemperatureUnit.Fahrenheit ? $"{number}°F" : $"{number}°C";
    }
}
