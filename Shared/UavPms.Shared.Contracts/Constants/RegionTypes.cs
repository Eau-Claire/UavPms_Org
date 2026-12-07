namespace UavPms.Shared.Contracts.Constants;

/// <summary>
/// Hằng số loại vùng hành chính 2 cấp (địa giới 01/7/2025):
/// Cấp 1 (City, Province) dùng để gom nhóm; Cấp 2 (Ward, Commune) là vùng vận hành duy nhất.
/// </summary>
public static class RegionTypes
{
    public const string City = "City";
    public const string Province = "Province";
    public const string Ward = "Ward";
    public const string Commune = "Commune";

    public static bool TryNormalize(string? value, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = string.Empty;
            return false;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, City, StringComparison.OrdinalIgnoreCase))
        {
            normalized = City;
            return true;
        }

        if (string.Equals(trimmed, Province, StringComparison.OrdinalIgnoreCase))
        {
            normalized = Province;
            return true;
        }

        if (string.Equals(trimmed, Ward, StringComparison.OrdinalIgnoreCase))
        {
            normalized = Ward;
            return true;
        }

        if (string.Equals(trimmed, Commune, StringComparison.OrdinalIgnoreCase))
        {
            normalized = Commune;
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    public static bool IsLevel1(string? value) =>
        TryNormalize(value, out var normalized) && (normalized == City || normalized == Province);

    public static bool IsLevel2(string? value) =>
        TryNormalize(value, out var normalized) && (normalized == Ward || normalized == Commune);
}
