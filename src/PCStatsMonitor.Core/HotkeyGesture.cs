namespace PCStatsMonitor.Core;

[Flags]
public enum HotkeyModifiers
{
    None    = 0,
    Alt     = 0x1, // values match Win32 RegisterHotKey MOD_* flags
    Control = 0x2,
    Shift   = 0x4,
    Win     = 0x8,
}

/// <summary>
/// A global shortcut: modifiers plus one Win32 virtual-key code. Stored in settings as
/// text ("Ctrl+Alt+P"). Supported keys: A–Z, 0–9, F1–F24.
/// </summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, uint VirtualKey)
{
    private const uint VkA = 0x41, VkZ = 0x5A, Vk0 = 0x30, Vk9 = 0x39, VkF1 = 0x70, VkF24 = 0x87;

    public static bool IsSupportedKey(uint vk) =>
        vk is >= VkA and <= VkZ or >= Vk0 and <= Vk9 or >= VkF1 and <= VkF24;

    private static bool IsFunctionKey(uint vk) => vk is >= VkF1 and <= VkF24;

    /// <summary>
    /// Needs Ctrl, Alt or Win, so a shortcut never swallows normal typing (Shift+letter is
    /// just a capital). Function keys may stand alone or with Shift.
    /// </summary>
    public bool IsValid =>
        IsSupportedKey(VirtualKey)
        && (IsFunctionKey(VirtualKey)
            || (Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0);

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey));
        return string.Join("+", parts);
    }

    /// <summary>The individual key captions, e.g. ["Ctrl", "Alt", "P"].</summary>
    public IReadOnlyList<string> Parts => ToString().Split('+');

    public static string KeyName(uint vk) => vk switch
    {
        >= VkF1 and <= VkF24 => $"F{vk - VkF1 + 1}",
        _ => ((char)vk).ToString(),
    };

    /// <summary>Parses "Ctrl+Alt+P"; null for empty (shortcut off) or unrecognised text.</summary>
    public static HotkeyGesture? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var mods = HotkeyModifiers.None;
        uint? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL": mods |= HotkeyModifiers.Control; break;
                case "ALT": mods |= HotkeyModifiers.Alt; break;
                case "SHIFT": mods |= HotkeyModifiers.Shift; break;
                case "WIN": mods |= HotkeyModifiers.Win; break;
                default:
                    if (key is not null) return null; // two non-modifier keys
                    key = ParseKey(raw);
                    if (key is null) return null;
                    break;
            }
        }
        if (key is null) return null;
        var gesture = new HotkeyGesture(mods, key.Value);
        return gesture.IsValid ? gesture : null;
    }

    private static uint? ParseKey(string raw)
    {
        string k = raw.ToUpperInvariant();
        if (k.Length == 1 && IsSupportedKey(k[0]))
            return k[0];
        if (k.Length >= 2 && k[0] == 'F' && int.TryParse(k[1..], out int n) && n is >= 1 and <= 24)
            return (uint)(VkF1 + n - 1);
        return null;
    }
}
