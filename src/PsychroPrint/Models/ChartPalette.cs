namespace PsychroPrint.Models;

public sealed record ChartPalette
{
    public string Ink { get; init; } = "#183342";
    public string MutedText { get; init; } = "#5B7180";
    public string MinorGrid { get; init; } = "#D5DFE4";
    public string MajorGrid { get; init; } = "#BBCAD2";
    public string Paper { get; init; } = "#FFFFFF";
    public string PlotBackground { get; init; } = "#F8FBFC";
    public string ValidRegion { get; init; } = "#EDF7F7";
    public string Saturation { get; init; } = "#0E6574";
    public string RelativeHumidity { get; init; } = "#C85447";
    public string WetBulb { get; init; } = "#2478A7";
    public string Enthalpy { get; init; } = "#308A65";
    public string SpecificVolume { get; init; } = "#79558F";
    public string StatePoint { get; init; } = "#F2A93B";

    public static ChartPalette Engineering { get; } = new();

    public static ChartPalette Monochrome { get; } = new()
    {
        Ink = "#111111",
        MutedText = "#555555",
        MinorGrid = "#DDDDDD",
        MajorGrid = "#A7A7A7",
        Paper = "#FFFFFF",
        PlotBackground = "#FFFFFF",
        ValidRegion = "#F4F4F4",
        Saturation = "#111111",
        RelativeHumidity = "#4A4A4A",
        WetBulb = "#666666",
        Enthalpy = "#242424",
        SpecificVolume = "#777777",
        StatePoint = "#FFFFFF",
    };

    public static ChartPalette Blueprint { get; } = new()
    {
        Ink = "#123C55",
        MutedText = "#4F7083",
        MinorGrid = "#D6E7EF",
        MajorGrid = "#A9CAD9",
        Paper = "#FFFFFF",
        PlotBackground = "#F5FBFE",
        ValidRegion = "#E8F5FA",
        Saturation = "#005F73",
        RelativeHumidity = "#B23A48",
        WetBulb = "#0077B6",
        Enthalpy = "#2A7F62",
        SpecificVolume = "#6A4C93",
        StatePoint = "#F4A261",
    };

    public static IReadOnlyDictionary<string, ChartPalette> BuiltInPresets { get; } =
        new Dictionary<string, ChartPalette>(StringComparer.OrdinalIgnoreCase)
        {
            ["Engineering"] = Engineering,
            ["Monochrome"] = Monochrome,
            ["Blueprint"] = Blueprint,
        };

    public void Validate()
    {
        foreach (var (name, value) in Colors())
        {
            if (!IsHexColor(value))
                throw new ArgumentException($"{name} must be a color in #RRGGBB format.", name);
        }
    }

    private IEnumerable<(string Name, string Value)> Colors()
    {
        yield return (nameof(Ink), Ink);
        yield return (nameof(MutedText), MutedText);
        yield return (nameof(MinorGrid), MinorGrid);
        yield return (nameof(MajorGrid), MajorGrid);
        yield return (nameof(Paper), Paper);
        yield return (nameof(PlotBackground), PlotBackground);
        yield return (nameof(ValidRegion), ValidRegion);
        yield return (nameof(Saturation), Saturation);
        yield return (nameof(RelativeHumidity), RelativeHumidity);
        yield return (nameof(WetBulb), WetBulb);
        yield return (nameof(Enthalpy), Enthalpy);
        yield return (nameof(SpecificVolume), SpecificVolume);
        yield return (nameof(StatePoint), StatePoint);
    }

    public static bool IsHexColor(string? value)
        => value is { Length: 7 } &&
           value[0] == '#' &&
           value.Skip(1).All(character =>
               character is >= '0' and <= '9' or >= 'A' and <= 'F' or >= 'a' and <= 'f');
}
