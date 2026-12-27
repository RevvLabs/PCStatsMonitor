namespace PCStatsMonitor.Core;

/// <summary>Pure helpers for monitor brightness/contrast values and labels.</summary>
public static class DisplayAdjustment
{
    public static int ClampPercent(int value) => Math.Clamp(value, 0, 100);

    /// <summary>Scales a raw DDC/CI VCP value to 0–100 (monitors may report a max other than 100).</summary>
    public static int ToPercent(uint current, uint max) =>
        max == 0 ? 0 : ClampPercent((int)Math.Round(Math.Min(current, max) * 100.0 / max));

    /// <summary>Scales 0–100 back to the monitor's own VCP range.</summary>
    public static uint FromPercent(int percent, uint max) =>
        (uint)Math.Round(ClampPercent(percent) * max / 100.0);

    public static string BuildMonitorLabel(string? deviceName, string? friendlyName, int index)
    {
        if (!string.IsNullOrWhiteSpace(friendlyName))
            return friendlyName.Trim();

        if (!string.IsNullOrWhiteSpace(deviceName))
            return deviceName.Trim();

        return $"Display {index + 1}";
    }
}
