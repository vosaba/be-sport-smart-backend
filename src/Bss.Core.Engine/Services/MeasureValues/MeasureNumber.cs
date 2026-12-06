using System.Globalization;

namespace Bss.Core.Engine.Services.MeasureValues;

/// <summary>
/// How a number measure's text is read, everywhere values are checked: the invariant culture (a dot for decimals,
/// whatever the server's language), an optional sign, exponent and surrounding spaces, and nothing that isn't a
/// finite number. No thousands separators: "135,2" is refused rather than read as 1352.
/// </summary>
public static class MeasureNumber
{
    public const NumberStyles Styles = NumberStyles.Float;

    public static bool TryParse(string? text, out double value)
        => double.TryParse(text, Styles, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
