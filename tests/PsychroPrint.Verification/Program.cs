using System.Globalization;
using PsychroLib;
using PsychroPrint.Models;
using PsychroPrint.Rendering;
using PsychroPrint.Services;

var failures = new List<string>();

void Check(bool condition, string message)
{
    if (!condition)
        failures.Add(message);
}

void Near(double actual, double expected, double tolerance, string message)
    => Check(Math.Abs(actual - expected) <= tolerance, $"{message}: expected {expected:R}, received {actual:R}");

var psychrometrics = new Psychrometrics(UnitSystem.IP);
var seaLevelPressure = psychrometrics.GetStandardAtmPressure(0);
var fiveThousandFootPressure = psychrometrics.GetStandardAtmPressure(5000);
Near(seaLevelPressure, 14.696, 1e-9, "Sea-level standard pressure");
Near(fiveThousandFootPressure, 12.2278306839798, 1e-10, "5,000 ft standard pressure");
Check(fiveThousandFootPressure < seaLevelPressure, "Pressure must decrease as elevation increases.");

var humidityRatio = psychrometrics.GetHumRatioFromRelHum(80, 0.50, seaLevelPressure);
Near(humidityRatio, 0.0109243600052444, 1e-12, "80 F / 50% RH humidity ratio");
Near(psychrometrics.GetTWetBulbFromRelHum(80, 0.50, seaLevelPressure), 66.6619771812684, 1e-10, "80 F / 50% RH wet bulb");
Near(psychrometrics.GetTDewPointFromRelHum(80, 0.50), 59.7065361134699, 1e-10, "80 F / 50% RH dew point");
Near(psychrometrics.GetMoistAirEnthalpy(80, humidityRatio), 31.1787792329506, 1e-10, "80 F / 50% RH enthalpy");
Near(psychrometrics.GetMoistAirVolume(80, humidityRatio, seaLevelPressure), 13.8440496616941, 1e-10, "80 F / 50% RH specific volume");

var settings = new ChartSettings
{
    ElevationFeet = 5000,
    MinDryBulbF = 20,
    MaxDryBulbF = 120,
    MaxHumidityGrainsPerLb = 220,
    PaperName = "Tabloid / Ledger",
    PaperWidthInches = 17,
    PaperHeightInches = 11,
    StatePoints =
    [
        new StatePoint("ROOM", 75, 50),
        new StatePoint("OSA", 95, 35),
    ],
};

var builder = new PsychrometricChartBuilder();
var result = builder.Build(settings);
Near(result.Scene.PageWidth, 1224, 1e-9, "Tabloid landscape PDF width");
Near(result.Scene.PageHeight, 792, 1e-9, "Tabloid landscape PDF height");
Near(result.PressurePsia, fiveThousandFootPressure, 1e-10, "Chart pressure");
Check(result.PsychrometricCurveCount > 40, "Chart should contain a full set of psychrometric curve segments.");
Check(result.Scene.Elements.Count > 100, "Chart scene should contain substantial vector content.");
Check(result.Scene.Elements.OfType<SceneCircle>().Count() == 2, "Both in-range state points should be rendered.");
Check(result.Scene.Elements.OfType<SceneText>().Any(text => text.Text == "ENTHALPY - BTU / LB DRY AIR"),
    "The printed chart must include a separate sloped enthalpy scale.");
Check(!result.Scene.Elements.OfType<SceneText>().Any(text => text.Text == "WET BULB (deg F)"),
    "The chart must not include a redundant interior wet-bulb title.");
Check(result.Scene.Elements.OfType<SceneText>().Any(text => text.Text == "HUMIDITY RATIO - GRAINS MOISTURE / LB DRY AIR"),
    "The default right-side humidity-ratio ruler must identify grains per pound of dry air.");
Check(result.Scene.Elements.OfType<SceneText>().Any(text => text.Text == "200"),
    "The default humidity-ratio ruler must display numbered grains-per-pound values.");
var poundsPerPound = builder.Build(WithHumidityRatioUnit(settings, HumidityRatioUnit.PoundsPerPound));
Check(poundsPerPound.Scene.Elements.OfType<SceneText>().Any(text => text.Text == "HUMIDITY RATIO - LB MOISTURE / LB DRY AIR"),
    "The optional humidity-ratio ruler must identify lb/lb units.");
Check(poundsPerPound.Scene.Elements.OfType<SceneText>().Any(text => text.Text == "0.020"),
    "The optional lb/lb humidity-ratio ruler must display decimal values.");
Near(poundsPerPound.Scene.PlotBounds.Width, result.Scene.PlotBounds.Width, 1e-9,
    "Changing humidity-ratio display units must not change chart geometry");
Check(!result.Scene.Elements.OfType<SceneText>().Any(text =>
        text.Text.Contains("Vector print output", StringComparison.OrdinalIgnoreCase) ||
        text.Text.Contains("IP units |", StringComparison.OrdinalIgnoreCase)),
    "The printed chart must not contain a footer.");
Check(!result.Scene.Elements.OfType<SceneText>().Any(text =>
        text.Text.Contains("Pressure used", StringComparison.OrdinalIgnoreCase) ||
        text.Text.Contains("Pressure calculated", StringComparison.OrdinalIgnoreCase) ||
        text.Text.Contains("Standard-atmosphere pressure", StringComparison.OrdinalIgnoreCase)),
    "The printed chart must not include pressure wording in its header or footer.");
var wetBulbColorForLabels = SceneColor.FromHex("#2478A7");
var interiorWetBulbValueLabels = result.Scene.Elements.OfType<SceneText>()
    .Where(text =>
        text.Fill == wetBulbColorForLabels &&
        text.Text.EndsWith(" F WB", StringComparison.Ordinal) &&
        text.Position.X > result.Scene.PlotBounds.X &&
        text.Position.X < result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width &&
        text.Position.Y > result.Scene.PlotBounds.Y &&
        text.Position.Y < result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height)
    .ToList();
Check(interiorWetBulbValueLabels.Count >= 6 && interiorWetBulbValueLabels.All(text => text.RotationDegrees > 5),
    "Wet-bulb values must be distributed inside the plot and aligned with their constant-property lines.");
Check(interiorWetBulbValueLabels.Any(text =>
        double.TryParse(text.Text.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        Math.Abs(value / 10.0 - Math.Round(value / 10.0)) > 0.1),
    "Interior wet-bulb values must include the intermediate 5 F labels, not only 10 F labels.");
var rhLabelPositions = result.Scene.Elements.OfType<SceneText>()
    .Where(text => text.Fill == SceneColor.FromHex("#C85447") && text.Text.EndsWith('%'))
    .Select(text => text.Position.X)
    .ToList();
Check(rhLabelPositions.Count >= 6 && rhLabelPositions.Max() - rhLabelPositions.Min() > result.Scene.PlotBounds.Width * 0.25,
    "Relative-humidity labels must be staggered across multiple chart locations.");
var propertyLabelColors = new HashSet<SceneColor>
{
    SceneColor.FromHex("#C85447"),
    SceneColor.FromHex("#2478A7"),
    SceneColor.FromHex("#308A65"),
    SceneColor.FromHex("#79558F"),
};
var distributedPropertyLabels = result.Scene.Elements.OfType<SceneText>()
    .Where(text =>
        propertyLabelColors.Contains(text.Fill) &&
        text.Position.X > result.Scene.PlotBounds.X &&
        text.Position.X < result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width &&
        text.Position.Y > result.Scene.PlotBounds.Y &&
        text.Position.Y < result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height &&
        (text.Text.EndsWith('%') ||
         text.Text.EndsWith(" F WB", StringComparison.Ordinal) ||
         double.TryParse(text.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
    .ToList();
for (var leftIndex = 0; leftIndex < distributedPropertyLabels.Count; leftIndex++)
{
    var leftBounds = LabelBounds(distributedPropertyLabels[leftIndex], 2.0);
    for (var rightIndex = leftIndex + 1; rightIndex < distributedPropertyLabels.Count; rightIndex++)
    {
        var rightBounds = LabelBounds(distributedPropertyLabels[rightIndex], 2.0);
        Check(!Intersects(leftBounds, rightBounds),
            $"Distributed property labels must not overlap: '{distributedPropertyLabels[leftIndex].Text}' and '{distributedPropertyLabels[rightIndex].Text}'.");
    }
}
var enthalpyColor = SceneColor.FromHex("#308A65");
Check(result.Scene.Elements.OfType<SceneLine>().Any(line =>
        line.Stroke == enthalpyColor &&
        Math.Sqrt(Math.Pow(line.End.X - line.Start.X, 2) + Math.Pow(line.End.Y - line.Start.Y, 2)) > result.Scene.PlotBounds.Height * 0.45),
    "The enthalpy scale must be rendered as one long straight line.");
Check(result.Scene.Elements.OfType<ScenePolyline>()
        .Where(polyline => polyline.Stroke == enthalpyColor)
        .SelectMany(polyline => polyline.Points)
        .All(point => Inside(result.Scene.PlotBounds, point)),
    "Enthalpy subdivisions must be clipped at the plot's left and top borders.");
Check(result.Scene.Elements.OfType<SceneLine>()
        .Where(line => line.Stroke == enthalpyColor)
        .All(line => Inside(result.Scene.PlotBounds, line.Start) && Inside(result.Scene.PlotBounds, line.End)),
    "The enthalpy ruler and ticks must not overflow the plot frame.");
var fineWetBulbLines = result.Scene.Elements.OfType<ScenePolyline>()
    .Where(polyline => polyline.Stroke == SceneColor.FromHex("#2478A7"))
    .ToList();
Check(fineWetBulbLines.Count >= 45 && fineWetBulbLines.All(polyline => polyline.Dash is { Length: > 0 }),
    "Fine mode must render the interior wet-bulb family at 1 F increments using only dotted lines.");

var fineEnthalpyLines = result.Scene.Elements.OfType<ScenePolyline>()
    .Where(polyline => polyline.Stroke == enthalpyColor)
    .ToList();
var fractionalEnthalpyExtensions = fineEnthalpyLines
    .Where(polyline => polyline.Dash is { Length: > 0 })
    .ToList();
Check(fractionalEnthalpyExtensions.Count >= 75,
    "Fine mode must include dense 0.2 Btu/lb dashed enthalpy subdivisions between the ruler and saturation curve.");
Check(fineEnthalpyLines.Count(polyline => polyline.Dash is null) >= 20,
    "Fine mode must retain solid whole-Btu enthalpy extensions and solid 5 Btu/lb chart lines.");

var interiorEnthalpyLines = fineEnthalpyLines
    .Where(polyline => polyline.Points.Count > 12)
    .ToList();
Check(interiorEnthalpyLines.Count >= 5, "The chart must include multiple constant-enthalpy lines inside the valid-air region.");
foreach (var line in interiorEnthalpyLines)
{
    var point = line.Points[line.Points.Count / 2];
    var temperature = settings.MinDryBulbF +
        (point.X - result.Scene.PlotBounds.X) / result.Scene.PlotBounds.Width *
        (settings.MaxDryBulbF - settings.MinDryBulbF);
    var ratio = (result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height - point.Y) /
        result.Scene.PlotBounds.Height * settings.MaxHumidityGrainsPerLb / 7000;
    var enthalpy = psychrometrics.GetMoistAirEnthalpy(temperature, ratio);
    Check(Math.Abs(enthalpy / 5.0 - Math.Round(enthalpy / 5.0)) < 0.01 && line.Dash is null,
        $"Only solid 5 Btu/lb enthalpy lines may continue past saturation into the chart (found {enthalpy:0.###} Btu/lb, dashed: {line.Dash is not null}).");
}
var inkColor = SceneColor.FromHex("#183342");
var humidityRuler = result.Scene.Elements.OfType<SceneLine>().FirstOrDefault(line =>
        line.Stroke == inkColor &&
        line.Start.X > result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width &&
        Math.Abs(line.End.X - line.Start.X) < 0.001 &&
        Math.Abs(line.End.Y - line.Start.Y) > result.Scene.PlotBounds.Height * 0.95);
Check(humidityRuler is not null,
    "The humidity-ratio scale must include a separate straight vertical ruler to the right of the plot.");
Check(humidityRuler is not null &&
      humidityRuler.Start.X - (result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width) > 35,
    "The chart-boundary wet-bulb scale and humidity-ratio ruler must have a clear visual separation.");
var thirtySevenDegreeSaturationGrains = psychrometrics.GetSatHumRatio(37, fiveThousandFootPressure) * 7000;
var thirtySevenDegreeOrdinate = result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height -
    thirtySevenDegreeSaturationGrains / settings.MaxHumidityGrainsPerLb * result.Scene.PlotBounds.Height;
Check(result.Scene.Elements.OfType<SceneLine>().Any(line =>
        Math.Abs(line.Start.Y - thirtySevenDegreeOrdinate) < 0.001 &&
        Math.Abs(line.End.Y - thirtySevenDegreeOrdinate) < 0.001 &&
        line.Start.X < result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width &&
        Math.Abs(line.End.X - (result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width)) < 0.001),
    "Fine-grid mode must draw each 1 F saturation-derived ordinate only to the chart boundary.");

var wetBulbColor = SceneColor.FromHex("#2478A7");
var plotRight = result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width;
var seventyWetBulbGrains = psychrometrics.GetHumRatioFromTWetBulb(settings.MaxDryBulbF, 70, fiveThousandFootPressure) * 7000;
var seventyWetBulbOrdinate = result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height -
    seventyWetBulbGrains / settings.MaxHumidityGrainsPerLb * result.Scene.PlotBounds.Height;
var seventyWetBulbTick = result.Scene.Elements.OfType<SceneLine>().FirstOrDefault(line =>
{
    if (line.Stroke != wetBulbColor || line.Start.X >= plotRight || line.End.X <= plotRight)
        return false;
    var fraction = (plotRight - line.Start.X) / (line.End.X - line.Start.X);
    var intersectionY = line.Start.Y + fraction * (line.End.Y - line.Start.Y);
    return Math.Abs(intersectionY - seventyWetBulbOrdinate) < 0.01;
});
Check(seventyWetBulbTick is not null &&
      seventyWetBulbTick.End.X > seventyWetBulbTick.Start.X &&
      seventyWetBulbTick.End.Y > seventyWetBulbTick.Start.Y,
    "Right-side wet-bulb ticks must continue their calculated wet-bulb lines at an angle beyond the chart boundary.");
Check(humidityRuler is not null && result.Scene.Elements.OfType<SceneText>().Any(text =>
        text.Text == "70" &&
        text.Position.X > plotRight &&
        text.Position.X < humidityRuler.Start.X &&
        text.RotationDegrees > 5),
    "Numbered wet-bulb values must follow the angled boundary ticks without entering the humidity-ratio ruler.");

var seventyOneWetBulbGrains = psychrometrics.GetHumRatioFromTWetBulb(settings.MaxDryBulbF, 71, fiveThousandFootPressure) * 7000;
var seventyOneWetBulbOrdinate = result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height -
    seventyOneWetBulbGrains / settings.MaxHumidityGrainsPerLb * result.Scene.PlotBounds.Height;
var seventyOneWetBulbTick = result.Scene.Elements.OfType<SceneLine>().FirstOrDefault(line =>
{
    if (line.Stroke != wetBulbColor || line.Start.X >= plotRight || line.End.X <= plotRight)
        return false;
    var fraction = (plotRight - line.Start.X) / (line.End.X - line.Start.X);
    var intersectionY = line.Start.Y + fraction * (line.End.Y - line.Start.Y);
    return Math.Abs(intersectionY - seventyOneWetBulbOrdinate) < 0.01;
});
Check(seventyWetBulbTick is not null && seventyOneWetBulbTick is not null &&
      Math.Sqrt(Math.Pow(seventyWetBulbTick.End.X - seventyWetBulbTick.Start.X, 2) + Math.Pow(seventyWetBulbTick.End.Y - seventyWetBulbTick.Start.Y, 2)) >
      Math.Sqrt(Math.Pow(seventyOneWetBulbTick.End.X - seventyOneWetBulbTick.Start.X, 2) + Math.Pow(seventyOneWetBulbTick.End.Y - seventyOneWetBulbTick.Start.Y, 2)) * 1.5,
    "Fine mode must use short 1 F wet-bulb ticks and longer numbered 5 F ticks.");
Check(!result.Scene.Elements.OfType<SceneLine>().Any(line =>
        line.Stroke == wetBulbColor &&
        line.Start.X < plotRight &&
        line.End.X > plotRight &&
        line.Start.Y > result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height - 0.1),
    "Clamped invalid wet-bulb values must not stack ticks at the zero-humidity-ratio corner.");

if (humidityRuler is not null)
{
    var ordinate005Grains = result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height -
        5 / settings.MaxHumidityGrainsPerLb * result.Scene.PlotBounds.Height;
    var ordinate020Grains = result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height -
        20 / settings.MaxHumidityGrainsPerLb * result.Scene.PlotBounds.Height;
    var minorTick = result.Scene.Elements.OfType<SceneLine>()
        .Where(line => Math.Abs(line.Start.Y - ordinate005Grains) < 0.001 && Math.Abs(line.End.Y - ordinate005Grains) < 0.001)
        .OrderByDescending(line => Math.Abs(line.End.X - line.Start.X))
        .FirstOrDefault(line => line.Start.X > result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width + 10);
    var majorTick = result.Scene.Elements.OfType<SceneLine>()
        .Where(line => Math.Abs(line.Start.Y - ordinate020Grains) < 0.001 && Math.Abs(line.End.Y - ordinate020Grains) < 0.001)
        .OrderByDescending(line => Math.Abs(line.End.X - line.Start.X))
        .FirstOrDefault(line => line.Start.X > result.Scene.PlotBounds.X + result.Scene.PlotBounds.Width + 10);
    Check(minorTick is not null && majorTick is not null &&
          Math.Abs(majorTick.End.X - majorTick.Start.X) > Math.Abs(minorTick.End.X - minorTick.Start.X) * 1.5 &&
          majorTick.StrokeWidth > minorTick.StrokeWidth,
        "Numbered 20 grains/lb humidity-ratio values must use longer, heavier major ticks than 5-grain subdivisions.");
}
var coarseGrid = builder.Build(WithGridIncrement(settings, 5));
Check(!coarseGrid.Scene.Elements.OfType<SceneLine>().Any(line =>
        Math.Abs(line.Start.Y - thirtySevenDegreeOrdinate) < 0.001 &&
        Math.Abs(line.End.Y - thirtySevenDegreeOrdinate) < 0.001 &&
        line.Start.X < coarseGrid.Scene.PlotBounds.X + coarseGrid.Scene.PlotBounds.Width &&
        Math.Abs(line.End.X - (coarseGrid.Scene.PlotBounds.X + coarseGrid.Scene.PlotBounds.Width)) < 0.001),
    "Saturation-derived 1 F humidity-ratio ordinates must be limited to fine-grid mode.");
var coarseWetBulbLines = coarseGrid.Scene.Elements.OfType<ScenePolyline>()
    .Where(polyline => polyline.Stroke == wetBulbColor)
    .ToList();
Check(coarseWetBulbLines.Count < fineWetBulbLines.Count && coarseWetBulbLines.All(polyline => polyline.Dash is { Length: > 0 }),
    "Coarser grids may reduce wet-bulb density, but wet-bulb lines must remain dotted in every mode.");
Check(!coarseGrid.Scene.Elements.OfType<ScenePolyline>().Any(polyline =>
        polyline.Stroke == enthalpyColor && polyline.Dash is { Length: > 0 }),
    "The 0.2 Btu/lb enthalpy subdivision band must be limited to the fine-grid mode.");
var oneDegreeVerticals = result.Scene.Elements.OfType<SceneLine>()
    .Count(line => Math.Abs(line.Start.X - line.End.X) < 0.001 && line.End.Y < result.Scene.PlotBounds.Y + result.Scene.PlotBounds.Height);
Check(oneDegreeVerticals >= 95, "The default chart must include approximately one vertical dry-bulb grid line per degree F.");

foreach (var polyline in result.Scene.Elements.OfType<ScenePolyline>())
{
    Check(polyline.Points.All(point => double.IsFinite(point.X) && double.IsFinite(point.Y)), "Polyline coordinates must be finite.");
    var bounds = result.Scene.PlotBounds;
    Check(polyline.Points.All(point =>
        point.X >= bounds.X - 0.01 &&
        point.X <= bounds.X + bounds.Width + 0.01 &&
        point.Y >= bounds.Y - 0.01 &&
        point.Y <= bounds.Y + bounds.Height + 0.01),
        "Psychrometric polylines must remain inside their printable bounds.");
}

var highElevation = builder.Build(WithElevation(settings, 10_000));
Check(highElevation.PressurePsia < result.PressurePsia, "10,000 ft chart pressure must be below 5,000 ft chart pressure.");
Check(highElevation.Scene.Elements.Count > 100, "High-elevation chart should remain fully populated.");

var monochrome = builder.Build(WithPalette(settings, ChartPalette.Monochrome));
Check(monochrome.Scene.Elements.OfType<ScenePolyline>().Any(polyline =>
        polyline.Stroke == SceneColor.FromHex(ChartPalette.Monochrome.RelativeHumidity)),
    "A selected color palette must control the rendered relative-humidity family.");
Check(monochrome.Scene.Elements.OfType<SceneRectangle>().Any(rectangle =>
        rectangle.Bounds.X == 0 && rectangle.Bounds.Y == 0 &&
        rectangle.Fill == SceneColor.FromHex(ChartPalette.Monochrome.Paper)),
    "A selected color palette must control the rendered paper color.");

var presetTestFolder = Path.Combine(Path.GetTempPath(), $"PsychroPrint-Preset-{Guid.NewGuid():N}");
var presetStore = new ColorPresetStore(Path.Combine(presetTestFolder, "color-presets.json"));
try
{
    var savedPresets = new Dictionary<string, ChartPalette>(StringComparer.OrdinalIgnoreCase)
    {
        ["Field markup"] = ChartPalette.Blueprint with { StatePoint = "#FF00AA" },
    };
    presetStore.Save(savedPresets);
    var loadedPresets = presetStore.Load();
    Check(loadedPresets.TryGetValue("Field markup", out var loadedPalette) && loadedPalette == savedPresets["Field markup"],
        "Custom color presets must round-trip through persistent storage.");
}
finally
{
    if (Directory.Exists(presetTestFolder))
        Directory.Delete(presetTestFolder, true);
}

var outputPath = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.GetFullPath(Path.Combine("output", "pdf", "PsychroPrint_Sample_11x17.pdf"));
PdfExporter.Export(result.Scene, outputPath, "Psychrometric Chart - IP Units - Verification Sample");

var pdfBytes = File.ReadAllBytes(outputPath);
var pdfText = System.Text.Encoding.ASCII.GetString(pdfBytes);
Check(pdfBytes.Length > 50_000, "PDF should contain detailed vector chart content.");
Check(pdfText.StartsWith("%PDF-1.4", StringComparison.Ordinal), "PDF header is missing.");
Check(pdfText.Contains("/MediaBox [0 0 1224 792]", StringComparison.Ordinal), "PDF MediaBox must be exact 17 x 11 inches.");
Check(pdfText.Contains("PsychroLib 2.5.0", StringComparison.Ordinal), "PDF metadata must identify the bundled calculation library.");
Check(pdfText.Count(character => character == 'l') > 1000, "PDF should contain vector line/path operations.");
Check(pdfText.EndsWith("%%EOF\n", StringComparison.Ordinal), "PDF trailer is incomplete.");

if (failures.Count > 0)
{
    Console.Error.WriteLine($"Verification failed with {failures.Count} issue(s):");
    foreach (var failure in failures)
        Console.Error.WriteLine($" - {failure}");
    return 1;
}

Console.WriteLine("PsychroPrint verification passed.");
Console.WriteLine($"Sea level: {seaLevelPressure.ToString("0.000", CultureInfo.InvariantCulture)} psia");
Console.WriteLine($"5,000 ft: {fiveThousandFootPressure.ToString("0.000", CultureInfo.InvariantCulture)} psia");
Console.WriteLine($"Scene: {result.Scene.Elements.Count:N0} elements, {result.PsychrometricCurveCount:N0} curve segments");
Console.WriteLine($"Sample PDF: {outputPath} ({pdfBytes.Length:N0} bytes)");
return 0;

static ChartSettings WithElevation(ChartSettings source, double elevation) => new()
{
    ElevationFeet = elevation,
    MinDryBulbF = source.MinDryBulbF,
    MaxDryBulbF = source.MaxDryBulbF,
    MaxHumidityGrainsPerLb = source.MaxHumidityGrainsPerLb,
    HumidityRatioUnit = source.HumidityRatioUnit,
    DryBulbGridIncrementF = source.DryBulbGridIncrementF,
    PaperName = source.PaperName,
    PaperWidthInches = source.PaperWidthInches,
    PaperHeightInches = source.PaperHeightInches,
    ShowRelativeHumidity = source.ShowRelativeHumidity,
    ShowWetBulb = source.ShowWetBulb,
    ShowEnthalpy = source.ShowEnthalpy,
    ShowSpecificVolume = source.ShowSpecificVolume,
    Palette = source.Palette,
    StatePoints = source.StatePoints,
};

static ChartSettings WithGridIncrement(ChartSettings source, double increment) => new()
{
    ElevationFeet = source.ElevationFeet,
    MinDryBulbF = source.MinDryBulbF,
    MaxDryBulbF = source.MaxDryBulbF,
    MaxHumidityGrainsPerLb = source.MaxHumidityGrainsPerLb,
    HumidityRatioUnit = source.HumidityRatioUnit,
    DryBulbGridIncrementF = increment,
    PaperName = source.PaperName,
    PaperWidthInches = source.PaperWidthInches,
    PaperHeightInches = source.PaperHeightInches,
    ShowRelativeHumidity = source.ShowRelativeHumidity,
    ShowWetBulb = source.ShowWetBulb,
    ShowEnthalpy = source.ShowEnthalpy,
    ShowSpecificVolume = source.ShowSpecificVolume,
    Palette = source.Palette,
    StatePoints = source.StatePoints,
};

static ChartSettings WithPalette(ChartSettings source, ChartPalette palette) => new()
{
    ElevationFeet = source.ElevationFeet,
    MinDryBulbF = source.MinDryBulbF,
    MaxDryBulbF = source.MaxDryBulbF,
    MaxHumidityGrainsPerLb = source.MaxHumidityGrainsPerLb,
    HumidityRatioUnit = source.HumidityRatioUnit,
    DryBulbGridIncrementF = source.DryBulbGridIncrementF,
    PaperName = source.PaperName,
    PaperWidthInches = source.PaperWidthInches,
    PaperHeightInches = source.PaperHeightInches,
    ShowRelativeHumidity = source.ShowRelativeHumidity,
    ShowWetBulb = source.ShowWetBulb,
    ShowEnthalpy = source.ShowEnthalpy,
    ShowSpecificVolume = source.ShowSpecificVolume,
    Palette = palette,
    StatePoints = source.StatePoints,
};

static ChartSettings WithHumidityRatioUnit(ChartSettings source, HumidityRatioUnit unit) => new()
{
    ElevationFeet = source.ElevationFeet,
    MinDryBulbF = source.MinDryBulbF,
    MaxDryBulbF = source.MaxDryBulbF,
    MaxHumidityGrainsPerLb = source.MaxHumidityGrainsPerLb,
    HumidityRatioUnit = unit,
    DryBulbGridIncrementF = source.DryBulbGridIncrementF,
    PaperName = source.PaperName,
    PaperWidthInches = source.PaperWidthInches,
    PaperHeightInches = source.PaperHeightInches,
    ShowRelativeHumidity = source.ShowRelativeHumidity,
    ShowWetBulb = source.ShowWetBulb,
    ShowEnthalpy = source.ShowEnthalpy,
    ShowSpecificVolume = source.ShowSpecificVolume,
    Palette = source.Palette,
    StatePoints = source.StatePoints,
};

static SceneRect LabelBounds(SceneText text, double padding)
{
    var width = Math.Max(text.FontSize * 1.5, text.Text.Length * text.FontSize * 0.56);
    var height = text.FontSize * 1.25;
    var radians = text.RotationDegrees * Math.PI / 180.0;
    var rotatedWidth = Math.Abs(width * Math.Cos(radians)) + Math.Abs(height * Math.Sin(radians));
    var rotatedHeight = Math.Abs(width * Math.Sin(radians)) + Math.Abs(height * Math.Cos(radians));
    return new SceneRect(
        text.Position.X - rotatedWidth / 2 - padding,
        text.Position.Y - rotatedHeight / 2 - padding,
        rotatedWidth + 2 * padding,
        rotatedHeight + 2 * padding);
}

static bool Intersects(SceneRect left, SceneRect right)
    => left.X < right.X + right.Width &&
       left.X + left.Width > right.X &&
       left.Y < right.Y + right.Height &&
       left.Y + left.Height > right.Y;

static bool Inside(SceneRect bounds, ScenePoint point, double tolerance = 0.01)
    => point.X >= bounds.X - tolerance &&
       point.X <= bounds.X + bounds.Width + tolerance &&
       point.Y >= bounds.Y - tolerance &&
       point.Y <= bounds.Y + bounds.Height + tolerance;
