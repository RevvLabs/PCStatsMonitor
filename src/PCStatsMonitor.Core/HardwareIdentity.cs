namespace PCStatsMonitor.Core;

/// <summary>Immutable identity record for a hardware component, resolved once at startup.</summary>
public sealed record HardwareIdentity(string Domain, string Vendor, string Model)
{
    public static readonly HardwareIdentity Unknown = new("Unknown", "Unknown", "Unknown");

    public string DisplayName => string.IsNullOrWhiteSpace(Vendor) || Vendor.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
        ? Model
        : string.IsNullOrWhiteSpace(Model) || Model.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            ? Vendor
            : $"{Vendor} {Model}";

    public override string ToString() => DisplayName;
}
