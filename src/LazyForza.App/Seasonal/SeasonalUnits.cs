using System.Globalization;
using System.Text.RegularExpressions;

namespace LazyForza.Seasonal;

public enum SeasonalUnitSystem { Metric, Imperial }

public static partial class SeasonalUnits
{
    private enum Dimension { Speed, Distance }
    private readonly record struct Measurement(decimal Value, string Unit)
    {
        public Dimension Kind => Unit is "mph" or "km/h" ? Dimension.Speed : Dimension.Distance;
        public bool TravelDistance => Unit is "mi" or "km";
        public decimal StandardValue => Unit switch { "mph" => Value * 1.609344m, "ft" => Value * .3048m, "mi" => Value * 1609.344m, "km" => Value * 1000m, _ => Value };
    }

    [GeneratedRegex(@"(?<![A-Za-z\d.,])(?<value>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)\s*(?<unit>英里[/／]小时|公里[/／]小时|千米[/／]小时|km/h|kph|mph|英尺|英里|公里|千米|kilometers?|kilometres?|meters?|metres?|miles?|feet|foot|ft|mi|km|m|米)(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Quantities();

    public static string FormatTarget(string source, SeasonalUnitSystem system) => Quantities().Replace(source, match => Format(Parse(match), system));

    public static string FormatRequirement(string translated, string source, SeasonalUnitSystem system)
    {
        // The translation may already contain a rounded conversion. Always prefer the official quantity.
        var originals = Quantities().Matches(source).Select(Parse).GroupBy(m => m.Kind).ToDictionary(g => g.Key, g => new Queue<Measurement>(g));
        return Quantities().Replace(translated, match =>
        {
            var local = Parse(match);
            var value = originals.TryGetValue(local.Kind, out var values) && values.Count > 0 ? values.Dequeue() : local;
            return Format(value, system);
        });
    }

    private static Measurement Parse(Match match)
    {
        var value = decimal.Parse(match.Groups["value"].Value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var unit = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "mph" or "英里/小时" or "英里／小时" => "mph",
            "km/h" or "kph" or "公里/小时" or "公里／小时" or "千米/小时" or "千米／小时" => "km/h",
            "feet" or "foot" or "ft" or "英尺" => "ft",
            "mile" or "miles" or "mi" or "英里" => "mi",
            "kilometer" or "kilometers" or "kilometre" or "kilometres" or "km" or "公里" or "千米" => "km",
            _ => "m"
        };
        return new(value, unit);
    }

    private static string Format(Measurement measurement, SeasonalUnitSystem system)
    {
        decimal value; string unit;
        if (measurement.Kind == Dimension.Speed)
        {
            value = system == SeasonalUnitSystem.Metric ? measurement.StandardValue : measurement.StandardValue / 1.609344m;
            unit = system == SeasonalUnitSystem.Metric ? "km/h" : "mph";
        }
        else if (measurement.TravelDistance)
        {
            value = measurement.StandardValue / (system == SeasonalUnitSystem.Metric ? 1000m : 1609.344m);
            unit = system == SeasonalUnitSystem.Metric ? "km" : "mi";
        }
        else
        {
            value = system == SeasonalUnitSystem.Metric ? measurement.StandardValue : measurement.StandardValue / .3048m;
            unit = system == SeasonalUnitSystem.Metric ? "m" : "ft";
        }
        return decimal.Round(value, 1, MidpointRounding.AwayFromZero).ToString("#,0.0", CultureInfo.InvariantCulture) + " " + unit;
    }
}
