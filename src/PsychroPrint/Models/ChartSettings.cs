namespace PsychroPrint.Models;

public sealed record PaperSizeOption(string Name, double WidthInches, double HeightInches, bool IsCustom = false)
{
    public override string ToString() => IsCustom
        ? Name
        : $"{Name} ({WidthInches:0.##} x {HeightInches:0.##} in)";

    public static IReadOnlyList<PaperSizeOption> Common { get; } =
    [
        new("Letter", 8.5, 11),
        new("Legal", 8.5, 14),
        new("Tabloid / Ledger", 11, 17),
        new("ANSI C", 17, 22),
        new("ANSI D", 22, 34),
        new("ANSI E", 34, 44),
        new("Arch A", 9, 12),
        new("Arch B", 12, 18),
        new("Arch C", 18, 24),
        new("Arch D", 24, 36),
        new("Arch E", 36, 48),
        new("Custom", 11, 17, true),
    ];
}

public sealed record StatePoint(string Label, double DryBulbF, double RelativeHumidityPercent)
{
    public override string ToString() => $"{Label}: {DryBulbF:0.#} F DB / {RelativeHumidityPercent:0.#}% RH";
}

public enum HumidityRatioUnit
{
    GrainsPerPound,
    PoundsPerPound,
}

public sealed class ChartSettings
{
    public double ElevationFeet { get; init; } = 0;
    public double MinDryBulbF { get; init; } = 20;
    public double MaxDryBulbF { get; init; } = 120;
    public double MaxHumidityGrainsPerLb { get; init; } = 220;
    public HumidityRatioUnit HumidityRatioUnit { get; init; } = HumidityRatioUnit.GrainsPerPound;
    public double DryBulbGridIncrementF { get; init; } = 1;
    public double PaperWidthInches { get; init; } = 17;
    public double PaperHeightInches { get; init; } = 11;
    public string PaperName { get; init; } = "Tabloid / Ledger";
    public bool ShowRelativeHumidity { get; init; } = true;
    public bool ShowWetBulb { get; init; } = true;
    public bool ShowEnthalpy { get; init; } = true;
    public bool ShowSpecificVolume { get; init; } = true;
    public ChartPalette Palette { get; init; } = ChartPalette.Engineering;
    public IReadOnlyList<StatePoint> StatePoints { get; init; } = [];

    public double PageWidthPoints => PaperWidthInches * 72.0;
    public double PageHeightPoints => PaperHeightInches * 72.0;

    public void Validate()
    {
        if (ElevationFeet is < -1_500 or > 30_000)
            throw new ArgumentOutOfRangeException(nameof(ElevationFeet), "Elevation must be between -1,500 and 30,000 ft.");
        if (MinDryBulbF is < -100 or > 300)
            throw new ArgumentOutOfRangeException(nameof(MinDryBulbF), "Minimum dry-bulb temperature must be between -100 and 300 F.");
        if (MaxDryBulbF <= MinDryBulbF + 10 || MaxDryBulbF > 350)
            throw new ArgumentOutOfRangeException(nameof(MaxDryBulbF), "Maximum dry-bulb temperature must be at least 10 F above the minimum and no more than 350 F.");
        if (MaxHumidityGrainsPerLb is < 20 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(MaxHumidityGrainsPerLb), "Maximum humidity ratio must be between 20 and 1,000 grains/lb dry air.");
        if (!Enum.IsDefined(HumidityRatioUnit))
            throw new ArgumentOutOfRangeException(nameof(HumidityRatioUnit), "Select a supported humidity-ratio unit.");
        if (DryBulbGridIncrementF is not (1 or 2 or 5))
            throw new ArgumentOutOfRangeException(nameof(DryBulbGridIncrementF), "Dry-bulb grid increment must be 1 F, 2 F, or 5 F.");
        if (PaperWidthInches is < 4 or > 60 || PaperHeightInches is < 4 or > 60)
            throw new ArgumentOutOfRangeException(nameof(PaperWidthInches), "Paper dimensions must be between 4 and 60 inches.");
        if (StatePoints.Any(p => p.RelativeHumidityPercent is <= 0 or > 100))
            throw new ArgumentOutOfRangeException(nameof(StatePoints), "State-point relative humidity must be above 0% and no more than 100%.");
        Palette.Validate();
    }
}
