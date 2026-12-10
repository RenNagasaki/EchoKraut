using System.Globalization;

namespace Echokraut.Helper.Functional;

/// <summary>Byte counts for the engine storage window: binary units (1024), one decimal above bytes.</summary>
public static class EngineStorageBytes
{
    private static readonly string[] Units = ["KB", "MB", "GB"];

    /// <summary><paramref name="culture"/> picks the decimal separator; default the plugin's text language.</summary>
    public static string Format(long bytes, CultureInfo? culture = null)
    {
        culture ??= TalkTextHelper.GetCulture(Echokraut.Localization.Loc.Language);
        if (bytes < 1024) return $"{System.Math.Max(bytes, 0)} B";
        var value = bytes / 1024d;
        var unit = 0;
        // 1023.96 KB would print as "1024.0 KB": promote once the rounded value reaches 1024.
        while (value >= 1023.95 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return value.ToString("0.0", culture) + " " + Units[unit];
    }
}
