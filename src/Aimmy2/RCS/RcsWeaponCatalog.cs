using System.Globalization;
using System.IO;
using Other;

namespace Aimmy2.RCS;

internal readonly record struct RecoilPoint(double Dx, double Dy, double DelayMs);

internal sealed record RcsWeaponProfile(
    string Name,
    string DisplayName,
    int Length,
    int Multiple,
    double SleepDivider,
    double SleepSuber);

internal static class RcsWeaponCatalog
{
    internal const double SensitivityMultiplier = 2.45;

    private static readonly IReadOnlyList<RcsWeaponProfile> Profiles =
    [
        new("ak47", "AK-47", 30, 6, 6.0, -0.1),
        new("m4a4", "M4A4", 30, 4, 4.0, -0.5),
        new("m4a1", "M4A1-S", 20, 4, 4.0, -0.6),
        new("galil", "Galil AR", 35, 4, 4.0, -0.8),
        new("famas", "FAMAS", 25, 4, 4.0, -0.4),
        new("sg553", "SG 553", 30, 4, 4.0, -0.9),
        new("aug", "AUG", 30, 4, 4.0, -0.9),
        new("p90", "P90", 50, 3, 3.0, -0.7),
        new("bizon", "PP-Bizon", 64, 3, 3.0, 0.9),
        new("ump45", "UMP-45", 25, 3, 3.0, -0.4),
        new("mac10", "MAC-10", 30, 3, 3.0, -2.2),
        new("mp5sd", "MP5-SD", 30, 3, 3.0, 0.0),
        new("mp7", "MP7", 30, 3, 3.0, 0.1),
        new("mp9", "MP9", 30, 3, 3.0, -0.3),
        new("m249", "M249", 100, 3, 3.0, -1.0),
        new("negev", "Negev", 150, 3, 3.0, -1.5),
        new("cz75", "CZ75-Auto", 12, 3, 3.0, -3.0)
    ];

    private static readonly Dictionary<string, RcsWeaponProfile> ProfileMap =
        Profiles.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> GsiWeaponMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["weapon_ak47"] = "ak47",
        ["weapon_m4a1"] = "m4a4",
        ["weapon_m4a1_silencer"] = "m4a1",
        ["weapon_m4a4"] = "m4a4",
        ["weapon_famas"] = "famas",
        ["weapon_galilar"] = "galil",
        ["weapon_aug"] = "aug",
        ["weapon_sg556"] = "sg553",
        ["weapon_p90"] = "p90",
        ["weapon_mp5sd"] = "mp5sd",
        ["weapon_mp7"] = "mp7",
        ["weapon_mp9"] = "mp9",
        ["weapon_mac10"] = "mac10",
        ["weapon_ump45"] = "ump45",
        ["weapon_bizon"] = "bizon",
        ["weapon_m249"] = "m249",
        ["weapon_negev"] = "negev",
        ["weapon_cz75a"] = "cz75"
    };

    internal static IReadOnlyList<RcsWeaponProfile> AllWeapons => Profiles;

    internal static RcsWeaponProfile? GetProfile(string? weaponName) =>
        !string.IsNullOrWhiteSpace(weaponName) && ProfileMap.TryGetValue(weaponName, out var profile)
            ? profile
            : null;

    internal static bool TryMapGsiWeapon(string? gsiWeaponName, out string patternName)
    {
        if (!string.IsNullOrWhiteSpace(gsiWeaponName) &&
            GsiWeaponMap.TryGetValue(gsiWeaponName.Trim(), out var mapped))
        {
            patternName = mapped;
            return true;
        }

        patternName = string.Empty;
        return false;
    }

    internal static List<RecoilPoint> LoadSubdividedPattern(
        string weaponName,
        double gameSensitivity,
        double intensity = 1.0,
        string patternsDir = "bin\\patterns")
    {
        var profile = GetProfile(weaponName);
        if (profile == null)
            return [];

        double safeSens = Math.Max(0.05, gameSensitivity);
        double safeIntensity = Math.Clamp(intensity, 0.1, 3.0);

        string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, patternsDir, $"{profile.Name}.csv");
        if (!File.Exists(filePath))
            filePath = Path.Combine(patternsDir, $"{profile.Name}.csv");

        if (!File.Exists(filePath))
        {
            LogManager.Log(LogManager.LogLevel.Warning, $"[RCS] 未找到弹道文件: {filePath}");
            return [];
        }

        var raw = new List<RecoilPoint>(profile.Length);
        foreach (string rawLine in File.ReadLines(filePath))
        {
            string line = rawLine.Trim().TrimStart('\uFEFF');
            if (string.IsNullOrEmpty(line))
                continue;

            string[] parts = line.Split(',');
            if (parts.Length < 3)
                continue;

            if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double dx) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double dy) &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double delay))
            {
                double scaledDx = dx * SensitivityMultiplier / safeSens * safeIntensity;
                double scaledDy = dy * SensitivityMultiplier / safeSens * safeIntensity;
                double roundedDelay = Math.Round(delay, 1);
                raw.Add(new RecoilPoint(scaledDx, scaledDy, roundedDelay));
            }
        }

        return Subdivide(raw, profile.Multiple, profile.Length);
    }

    internal static List<RecoilPoint> Subdivide(IReadOnlyList<RecoilPoint> pattern, int multiple, int length)
    {
        if (pattern.Count == 0)
            return [];

        int count = Math.Min(pattern.Count, Math.Max(1, length));
        if (multiple <= 1)
        {
            var copy = new List<RecoilPoint>(count);
            for (int i = 0; i < count; i++)
                copy.Add(pattern[i]);
            return copy;
        }

        var result = new List<RecoilPoint>(count * multiple);
        for (int i = 0; i < count; i++)
        {
            var pt = pattern[i];
            double baseDx = pt.Dx / multiple;
            double baseDy = pt.Dy / multiple;
            double remDx = pt.Dx;
            double remDy = pt.Dy;

            for (int j = 0; j < multiple; j++)
            {
                double subDx = j == multiple - 1 ? remDx : baseDx;
                double subDy = j == multiple - 1 ? remDy : baseDy;
                remDx -= baseDx;
                remDy -= baseDy;
                result.Add(new RecoilPoint(subDx, subDy, pt.DelayMs));
            }
        }

        return result;
    }
}
