using System.Globalization;

namespace Singularity.Utils;

/// <summary>
/// The one way counts are written for people: "3,267" on every machine. "N0" alone follows the
/// Windows language, so a Dutch or French Windows showed "3.267" inside English text.
/// </summary>
public static class CountFormat
{
    public static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>"1 track" / "3,267 tracks" (noun + "s" unless <paramref name="plural"/> is given).</summary>
    public static string Of(long value, string noun, string? plural = null) =>
        value == 1 ? $"1 {noun}" : $"{N(value)} {plural ?? noun + "s"}";
}
