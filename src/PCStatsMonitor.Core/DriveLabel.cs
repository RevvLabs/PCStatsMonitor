using System.Text.RegularExpressions;

namespace PCStatsMonitor.Core;

/// <summary>Display helpers for the storage card's drive chip.</summary>
public static partial class DriveLabel
{
    /// <summary>Puts a space between a capacity and its unit: "SN5100 500GB" → "SN5100 500 GB".
    /// Only touches whole size tokens (a number directly followed by MB/GB/TB/PB).</summary>
    public static string FormatModel(string? model) =>
        string.IsNullOrWhiteSpace(model) ? "" : SizeToken().Replace(model.Trim(), "$1 $2");

    /// <summary>"C: D:" → ["C", "D"]. One entry per mounted partition, colons dropped.</summary>
    public static IReadOnlyList<string> Letters(string? volumes)
    {
        if (string.IsNullOrWhiteSpace(volumes)) return [];
        return volumes
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => v.TrimEnd(':', '\\').ToUpperInvariant())
            .Where(v => v.Length > 0)
            .ToArray();
    }

    [GeneratedRegex(@"\b(\d+(?:\.\d+)?)(MB|GB|TB|PB)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SizeToken();
}
