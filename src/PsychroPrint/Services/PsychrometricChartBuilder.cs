using System.Globalization;
using PsychroLib;
using PsychroPrint.Models;
using PsychroPrint.Rendering;

namespace PsychroPrint.Services;

public sealed record ChartBuildResult(
    ChartScene Scene,
    double PressurePsia,
    double PressureInHg,
    int PsychrometricCurveCount);

public sealed class PsychrometricChartBuilder
{
    private const double GrainsPerPound = 7000.0;
    private const double MinimumDisplayGrains = 0.01;
    private const double GrainsScaleMinorIncrement = 5.0;
    private const double GrainsScaleIntermediateIncrement = 10.0;
    private const double GrainsScaleMajorIncrement = 20.0;
    private const double PoundsScaleMinorIncrementGrains = 0.001 * GrainsPerPound;
    private const double PoundsScaleMajorIncrementGrains = 0.002 * GrainsPerPound;
    private readonly Psychrometrics _psychrometrics = new(UnitSystem.IP);
    private readonly List<SceneRect> _lineLabelBounds = [];

    private SceneColor Ink = SceneColor.FromHex("#183342");
    private SceneColor Muted = SceneColor.FromHex("#5B7180");
    private SceneColor Grid = SceneColor.FromHex("#D5DFE4");
    private SceneColor GridMajor = SceneColor.FromHex("#BBCAD2");
    private SceneColor Paper = SceneColor.FromHex("#FFFFFF");
    private SceneColor PlotFill = SceneColor.FromHex("#F8FBFC");
    private SceneColor ValidFill = SceneColor.FromHex("#EDF7F7");
    private SceneColor Saturation = SceneColor.FromHex("#0E6574");
    private SceneColor RelativeHumidity = SceneColor.FromHex("#C85447");
    private SceneColor WetBulb = SceneColor.FromHex("#2478A7");
    private SceneColor Enthalpy = SceneColor.FromHex("#308A65");
    private SceneColor SpecificVolume = SceneColor.FromHex("#79558F");
    private SceneColor PointFill = SceneColor.FromHex("#F2A93B");

    public ChartBuildResult Build(ChartSettings settings)
    {
        settings.Validate();
        ApplyPalette(settings.Palette);
        _lineLabelBounds.Clear();

        var pressure = _psychrometrics.GetStandardAtmPressure(settings.ElevationFeet);
        if (_psychrometrics.GetSatVapPres(settings.MaxDryBulbF) >= pressure * 0.995)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings.MaxDryBulbF),
                "The maximum dry-bulb temperature is too close to the boiling point at this elevation. Lower the temperature range.");
        }

        var scene = new ChartScene(settings.PageWidthPoints, settings.PageHeightPoints);
        var baseScale = Math.Clamp(Math.Min(scene.PageWidth / 792.0, scene.PageHeight / 612.0), 0.72, 2.2);
        var margin = 30.0 * baseScale;
        var titleBand = 47.0 * baseScale;
        var bottomBand = 36.0 * baseScale;
        var leftBand = 48.0 * baseScale;
        var rightBand = 105.0 * baseScale;
        var plot = new SceneRect(
            margin + leftBand,
            margin + titleBand,
            scene.PageWidth - (2 * margin + leftBand + rightBand),
            scene.PageHeight - (2 * margin + titleBand + bottomBand));
        scene.PlotBounds = plot;

        scene.Add(new SceneRectangle(new SceneRect(0, 0, scene.PageWidth, scene.PageHeight), Paper));
        scene.Add(new SceneRectangle(plot, PlotFill, GridMajor, 0.8 * baseScale));

        double X(double temperature) => plot.X + (temperature - settings.MinDryBulbF) /
            (settings.MaxDryBulbF - settings.MinDryBulbF) * plot.Width;
        double Y(double grains) => plot.Y + plot.Height - grains / settings.MaxHumidityGrainsPerLb * plot.Height;

        var saturatedBoundary = SampleSaturation(settings, pressure, X, Y);
        var validArea = new List<ScenePoint>
        {
            new(plot.X, plot.Y + plot.Height),
            new(plot.X + plot.Width, plot.Y + plot.Height),
        };
        validArea.AddRange(saturatedBoundary.AsEnumerable().Reverse());
        if (validArea.Count >= 4)
            scene.Add(new ScenePolygon(validArea, ValidFill));

        DrawGrid(scene, settings, pressure, plot, baseScale, X, Y);

        var curveCount = 0;
        if (settings.ShowRelativeHumidity)
            curveCount += DrawRelativeHumidity(scene, settings, pressure, baseScale, X, Y);
        if (settings.ShowWetBulb)
            curveCount += DrawWetBulb(scene, settings, pressure, baseScale, X, Y);
        if (settings.ShowEnthalpy)
            curveCount += DrawEnthalpy(scene, settings, pressure, baseScale, X, Y);
        if (settings.ShowSpecificVolume)
            curveCount += DrawSpecificVolume(scene, settings, pressure, baseScale, X, Y);

        scene.Add(new ScenePolyline(saturatedBoundary, Saturation, 1.8 * baseScale));
        curveCount++;
        if (settings.ShowWetBulb)
        {
            DrawWetBulbScaleOnSaturation(scene, settings, pressure, baseScale, X, Y);
            DrawWetBulbScaleOnRightBoundary(scene, settings, pressure, baseScale, plot, X, Y);
        }

        DrawHumidityRatioScale(scene, settings, baseScale, plot, Y);
        DrawAxesAndTitles(scene, settings, baseScale, plot, X, Y);
        DrawLegend(scene, settings, baseScale, plot);
        DrawStatePoints(scene, settings, pressure, baseScale, X, Y);

        return new ChartBuildResult(scene, pressure, pressure * 2.0360206576, curveCount);
    }

    private List<ScenePoint> SampleSaturation(
        ChartSettings settings,
        double pressure,
        Func<double, double> x,
        Func<double, double> y)
    {
        var points = new List<ScenePoint>();
        foreach (var temperature in Range(settings.MinDryBulbF, settings.MaxDryBulbF, 0.25))
        {
            var grains = SaturatedGrains(temperature, pressure);
            points.Add(new ScenePoint(x(temperature), y(Math.Min(grains, settings.MaxHumidityGrainsPerLb))));
        }
        return points;
    }

    private void DrawGrid(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        SceneRect plot,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        var increment = settings.DryBulbGridIncrementF;
        var firstTemperature = Math.Ceiling(settings.MinDryBulbF / increment) * increment;
        for (var temperature = firstTemperature; temperature <= settings.MaxDryBulbF + 0.001; temperature += increment)
        {
            var major = IsMultiple(temperature, 10);
            var intermediate = IsMultiple(temperature, 5);
            var saturation = Math.Min(SaturatedGrains(temperature, pressure), settings.MaxHumidityGrainsPerLb);
            scene.Add(new SceneLine(
                new ScenePoint(x(temperature), y(0)),
                new ScenePoint(x(temperature), y(saturation)),
                major || intermediate ? GridMajor : Grid,
                (major ? 0.62 : intermediate ? 0.43 : 0.22) * scale));

            var shouldLabel = increment <= 2 ? intermediate : major;
            if (shouldLabel)
                scene.Add(new SceneText($"{temperature:0}", new ScenePoint(x(temperature), plot.Y + plot.Height + 15 * scale), 7.2 * scale, Ink, false, TextAnchor.Middle));

            var tickLength = (major ? 4.0 : intermediate ? 3.0 : 1.8) * scale;
            scene.Add(new SceneLine(
                new ScenePoint(x(temperature), plot.Y + plot.Height),
                new ScenePoint(x(temperature), plot.Y + plot.Height + tickLength),
                Ink,
                (major ? 0.75 : 0.45) * scale));
        }

        var minorIncrement = settings.HumidityRatioUnit == HumidityRatioUnit.GrainsPerPound
            ? GrainsScaleMinorIncrement
            : PoundsScaleMinorIncrementGrains;
        var majorIncrement = settings.HumidityRatioUnit == HumidityRatioUnit.GrainsPerPound
            ? GrainsScaleMajorIncrement
            : PoundsScaleMajorIncrementGrains;
        var intermediateIncrement = settings.HumidityRatioUnit == HumidityRatioUnit.GrainsPerPound
            ? GrainsScaleIntermediateIncrement
            : majorIncrement;
        for (var grains = 0.0; grains <= settings.MaxHumidityGrainsPerLb + 0.0000001; grains += minorIncrement)
        {
            var major = IsMultiple(grains, majorIncrement);
            var intermediate = !major && IsMultiple(grains, intermediateIncrement);
            var startTemperature = FindTemperatureAtSaturationGrains(settings, pressure, grains);
            scene.Add(new SceneLine(
                new ScenePoint(x(startTemperature), y(grains)),
                new ScenePoint(plot.X + plot.Width, y(grains)),
                major || intermediate ? GridMajor : Grid,
                (major ? 0.55 : intermediate ? 0.43 : 0.30) * scale));

        }

        if (settings.DryBulbGridIncrementF <= 1.001)
        {
            var plotRight = plot.X + plot.Width;
            var scaleMaxTemperature = FindTemperatureAtSaturationGrains(
                settings,
                pressure,
                settings.MaxHumidityGrainsPerLb);
            var fineFirstTemperature = Math.Ceiling(settings.MinDryBulbF);
            var fineLastTemperature = Math.Floor(scaleMaxTemperature);

            // Fine mode adds a constant-humidity-ratio ordinate for the saturated
            // humidity ratio corresponding to every 1 F temperature step.
            for (var temperature = fineFirstTemperature; temperature <= fineLastTemperature + 0.001; temperature += 1)
            {
                var grains = SaturatedGrains(temperature, pressure);
                var numbered = IsMultiple(temperature, 5);
                var ordinate = y(grains);
                scene.Add(new SceneLine(
                    new ScenePoint(x(temperature), ordinate),
                    new ScenePoint(plotRight, ordinate),
                    numbered ? GridMajor : Grid,
                    (numbered ? 0.30 : 0.18) * scale));
            }
        }
    }

    private void DrawHumidityRatioScale(
        ChartScene scene,
        ChartSettings settings,
        double scale,
        SceneRect plot,
        Func<double, double> y)
    {
        var plotRight = plot.X + plot.Width;
        var axisX = plotRight + 38 * scale;
        var isGrains = settings.HumidityRatioUnit == HumidityRatioUnit.GrainsPerPound;
        var minorIncrement = isGrains ? GrainsScaleMinorIncrement : PoundsScaleMinorIncrementGrains;
        var intermediateIncrement = isGrains ? GrainsScaleIntermediateIncrement : PoundsScaleMajorIncrementGrains;
        var majorIncrement = isGrains ? GrainsScaleMajorIncrement : PoundsScaleMajorIncrementGrains;
        var tickGrains = new List<double>();

        for (var grains = 0.0; grains <= settings.MaxHumidityGrainsPerLb + 0.0000001; grains += minorIncrement)
            tickGrains.Add(grains);

        if (tickGrains.Count == 0 || Math.Abs(tickGrains[^1] - settings.MaxHumidityGrainsPerLb) > 0.0000001)
            tickGrains.Add(settings.MaxHumidityGrainsPerLb);

        foreach (var grains in tickGrains)
        {
            var endpoint = Math.Abs(grains) < 0.0000001 || Math.Abs(grains - settings.MaxHumidityGrainsPerLb) < 0.0000001;
            var numbered = IsMultiple(grains, majorIncrement);
            var major = endpoint || numbered;
            var intermediate = !major && IsMultiple(grains, intermediateIncrement);
            var ordinate = y(grains);

            scene.Add(new SceneLine(
                new ScenePoint(axisX - (major ? 5.4 : intermediate ? 3.6 : 2.3) * scale, ordinate),
                new ScenePoint(axisX + (major ? 5.4 : intermediate ? 4.0 : 3.0) * scale, ordinate),
                Ink,
                (major ? 1.05 : intermediate ? 0.65 : 0.45) * scale));

            if (major)
            {
                var ratio = grains / GrainsPerPound;
                var label = isGrains
                    ? grains.ToString(numbered ? "0" : "0.##", CultureInfo.InvariantCulture)
                    : ratio.ToString(endpoint && !numbered ? "0.0000" : "0.000", CultureInfo.InvariantCulture);
                scene.Add(new SceneText(
                    label,
                    new ScenePoint(axisX + 8 * scale, ordinate + 2.4 * scale),
                    7.0 * scale,
                    Ink));
            }
        }

        scene.Add(new SceneLine(
            new ScenePoint(axisX, y(settings.MaxHumidityGrainsPerLb)),
            new ScenePoint(axisX, y(0)),
            Ink,
            1.2 * scale));
        scene.Add(new SceneText(
            isGrains
                ? "HUMIDITY RATIO - GRAINS MOISTURE / LB DRY AIR"
                : "HUMIDITY RATIO - LB MOISTURE / LB DRY AIR",
            new ScenePoint(axisX + 44 * scale, plot.Y + plot.Height / 2),
            7.6 * scale,
            Ink,
            true,
            TextAnchor.Middle,
            -90));
    }

    private int DrawRelativeHumidity(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        var count = 0;
        for (var percent = 10; percent <= 90; percent += 10)
        {
            var relativeHumidity = percent / 100.0;
            var points = SampleCurve(settings, x, y, temperature =>
            {
                var grains = _psychrometrics.GetHumRatioFromRelHum(temperature, relativeHumidity, pressure) * GrainsPerPound;
                return grains <= settings.MaxHumidityGrainsPerLb ? grains : null;
            });

            foreach (var segment in points)
            {
                scene.Add(new ScenePolyline(segment, RelativeHumidity, 0.75 * scale));
                count++;
            }

            var labelSegment = points.OrderByDescending(segment => segment.Count).FirstOrDefault();
            if (labelSegment is { Count: > 6 })
            {
                var labelFraction = 0.34 + ((percent / 10) % 3) * 0.20;
                TryAddLineLabel(
                    scene,
                    $"{percent}%",
                    labelSegment,
                    labelFraction,
                    -3.0 * scale,
                    6.4 * scale,
                    RelativeHumidity,
                    true,
                    scale);
            }
        }
        return count;
    }

    private int DrawWetBulb(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        var count = 0;
        var firstWetBulb = Math.Floor(settings.MinDryBulbF) - 20;
        var lastWetBulb = Math.Min(settings.MaxDryBulbF - 2, 120);

        for (var wetBulb = firstWetBulb; wetBulb <= lastWetBulb; wetBulb += 1)
        {
            var fiveDegree = IsMultiple(wetBulb, 5);
            var showLine = settings.DryBulbGridIncrementF <= 1.001 ||
                           (settings.DryBulbGridIncrementF <= 2.001 && IsMultiple(wetBulb, 2)) ||
                           fiveDegree;
            if (!showLine)
                continue;

            var fixedWetBulb = wetBulb;
            var segments = SampleCurve(settings, x, y, dryBulb =>
            {
                if (dryBulb < fixedWetBulb)
                    return null;
                var grains = _psychrometrics.GetHumRatioFromTWetBulb(dryBulb, fixedWetBulb, pressure) * GrainsPerPound;
                var saturation = SaturatedGrains(dryBulb, pressure);
                return grains is > MinimumDisplayGrains and <= double.MaxValue &&
                       grains <= saturation + 0.01 &&
                       grains <= settings.MaxHumidityGrainsPerLb
                    ? grains
                    : null;
            });

            foreach (var segment in segments)
            {
                var tenDegree = IsMultiple(wetBulb, 10);
                scene.Add(new ScenePolyline(
                    segment,
                    WetBulb,
                    (tenDegree ? 0.50 : fiveDegree ? 0.40 : 0.24) * scale,
                    fiveDegree ? [2.2, 2.0] : [0.7, 1.8]));
                count++;
            }

            if (fiveDegree)
            {
                var labelSegment = segments.OrderByDescending(segment => segment.Count).FirstOrDefault();
                if (labelSegment is { Count: > 12 })
                {
                    var slot = Math.Abs((int)Math.Round(wetBulb / 5.0)) % 3;
                    var labelFraction = 0.32 + slot * 0.18;
                    TryAddLineLabel(
                        scene,
                        $"{wetBulb:0} F WB",
                        labelSegment,
                        labelFraction,
                        -3.2 * scale,
                        5.7 * scale,
                        WetBulb,
                        false,
                        scale);
                }
            }
        }

        return count;
    }

    private void DrawWetBulbScaleOnSaturation(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        var scaleMaxTemperature = FindTemperatureAtSaturationGrains(
            settings,
            pressure,
            settings.MaxHumidityGrainsPerLb);
        var firstTick = Math.Ceiling(settings.MinDryBulbF);
        var lastTick = Math.Floor(scaleMaxTemperature);

        for (var wetBulb = firstTick; wetBulb <= lastTick + 0.001; wetBulb += 1)
        {
            var numbered = IsMultiple(wetBulb, 5);
            var showMinor = settings.DryBulbGridIncrementF <= 1.001 ||
                            (settings.DryBulbGridIncrementF <= 2.001 && IsMultiple(wetBulb, 2));
            if (!numbered && !showMinor)
                continue;

            var boundary = new ScenePoint(x(wetBulb), y(SaturatedGrains(wetBulb, pressure)));
            var (_, outward, angle) = SaturationDirections(settings, pressure, wetBulb, x, y);
            var inward = new ScenePoint(-outward.X, -outward.Y);
            var major = numbered && IsMultiple(wetBulb, 10);
            var tickEnd = Move(boundary, inward, (major ? 5.5 : numbered ? 4.2 : 2.2) * scale);
            scene.Add(new SceneLine(
                boundary,
                tickEnd,
                WetBulb,
                (major ? 1.0 : numbered ? 0.75 : 0.35) * scale));
            if (numbered)
            {
                scene.Add(new SceneText(
                    $"{wetBulb:0}",
                    Move(tickEnd, inward, 4.3 * scale),
                    (major ? 6.4 : 5.8) * scale,
                    WetBulb,
                    major,
                    TextAnchor.Middle,
                    angle));
            }
        }

    }

    private void DrawWetBulbScaleOnRightBoundary(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        SceneRect plot,
        Func<double, double> x,
        Func<double, double> y)
    {
        var rightDryBulb = settings.MaxDryBulbF;
        var plotRight = plot.X + plot.Width;
        var beforeDryBulb = rightDryBulb - Math.Min(0.5, (settings.MaxDryBulbF - settings.MinDryBulbF) * 0.01);
        var firstCandidate = Math.Ceiling(settings.MinDryBulbF - 30);
        var lastCandidate = Math.Floor(Math.Min(beforeDryBulb, 120));

        for (var wetBulb = firstCandidate; wetBulb <= lastCandidate + 0.001; wetBulb += 1)
        {
            var numbered = IsMultiple(wetBulb, 5);
            var showMinor = settings.DryBulbGridIncrementF <= 1.001 ||
                            (settings.DryBulbGridIncrementF <= 2.001 && IsMultiple(wetBulb, 2));
            if (!numbered && !showMinor)
                continue;

            double grains;
            double beforeGrains;
            try
            {
                grains = _psychrometrics.GetHumRatioFromTWetBulb(rightDryBulb, wetBulb, pressure) * GrainsPerPound;
                beforeGrains = _psychrometrics.GetHumRatioFromTWetBulb(beforeDryBulb, wetBulb, pressure) * GrainsPerPound;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                continue;
            }

            // PsychroLib clamps negative humidity ratios to a tiny positive
            // floor. Exclude that floor so invalid low wet-bulb values do not
            // stack into an unreadable group at W = 0.
            if (grains <= MinimumDisplayGrains || grains > settings.MaxHumidityGrainsPerLb ||
                beforeGrains <= MinimumDisplayGrains || beforeGrains > settings.MaxHumidityGrainsPerLb)
            {
                continue;
            }

            var before = new ScenePoint(x(beforeDryBulb), y(beforeGrains));
            var boundary = new ScenePoint(plotRight, y(grains));
            var angle = Math.Atan2(boundary.Y - before.Y, boundary.X - before.X) * 180.0 / Math.PI;
            var radians = angle * Math.PI / 180.0;
            var direction = new ScenePoint(Math.Cos(radians), Math.Sin(radians));
            var major = numbered && IsMultiple(wetBulb, 10);
            var tickLength = (major ? 11.5 : numbered ? 9.5 : 5.0) * scale;

            scene.Add(new SceneLine(
                Move(boundary, direction, -1.2 * scale),
                Move(boundary, direction, tickLength),
                WetBulb,
                (major ? 0.95 : numbered ? 0.75 : 0.40) * scale));

            if (numbered)
            {
                scene.Add(new SceneText(
                    $"{wetBulb:0}",
                    Move(boundary, direction, (major ? 19.0 : 17.0) * scale),
                    (major ? 6.0 : 5.6) * scale,
                    WetBulb,
                    major,
                    TextAnchor.Middle,
                    angle));
            }
        }
    }

    private int DrawEnthalpy(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        var maxRatio = settings.MaxHumidityGrainsPerLb / GrainsPerPound;
        var minEnthalpy = _psychrometrics.GetMoistAirEnthalpy(settings.MinDryBulbF, 0);
        var maxEnthalpy = _psychrometrics.GetMoistAirEnthalpy(settings.MaxDryBulbF, maxRatio);
        var first = Math.Floor(minEnthalpy / 5.0) * 5.0;
        var last = Math.Ceiling(maxEnthalpy / 5.0) * 5.0;
        var scaleMaxTemperature = FindTemperatureAtSaturationGrains(
            settings,
            pressure,
            settings.MaxHumidityGrainsPerLb);
        var scaleMinEnthalpy = _psychrometrics.GetSatAirEnthalpy(settings.MinDryBulbF, pressure);
        var scaleMaxEnthalpy = _psychrometrics.GetSatAirEnthalpy(scaleMaxTemperature, pressure);
        var count = 0;

        for (var enthalpy = first; enthalpy <= last; enthalpy += 5)
        {
            var fixedEnthalpy = enthalpy;
            var segments = SampleCurve(settings, x, y, temperature =>
            {
                if (_psychrometrics.GetMoistAirEnthalpy(temperature, 0) > fixedEnthalpy + 0.001)
                    return null;
                var ratio = _psychrometrics.GetHumRatioFromEnthalpyAndTDryBulb(fixedEnthalpy, temperature);
                var grains = ratio * GrainsPerPound;
                var resolvedEnthalpy = _psychrometrics.GetMoistAirEnthalpy(temperature, ratio);
                return Math.Abs(resolvedEnthalpy - fixedEnthalpy) < 0.01 &&
                       grains <= settings.MaxHumidityGrainsPerLb &&
                       grains <= SaturatedGrains(temperature, pressure) + 0.01
                    ? grains
                    : null;
            });

            // Anchor the family precisely to the saturated-air boundary when that
            // intersection is visible, instead of relying on the 0.5 F sampling step.
            if (fixedEnthalpy >= scaleMinEnthalpy &&
                fixedEnthalpy <= scaleMaxEnthalpy &&
                segments.Count > 0)
            {
                var saturationTemperature = FindTemperatureAtSaturationEnthalpy(
                    settings.MinDryBulbF,
                    scaleMaxTemperature,
                    pressure,
                    fixedEnthalpy);
                segments[0].Insert(0, new ScenePoint(
                    x(saturationTemperature),
                    y(SaturatedGrains(saturationTemperature, pressure))));
            }

            foreach (var segment in segments)
            {
                scene.Add(new ScenePolyline(
                    segment,
                    Enthalpy,
                    0.72 * scale));
                count++;
            }

            if (IsMultiple(enthalpy, 10))
            {
                var labelSegment = segments.OrderByDescending(segment => segment.Count).FirstOrDefault();
                if (labelSegment is { Count: > 12 })
                {
                    var slot = Math.Abs((int)Math.Round(enthalpy / 10.0)) % 3;
                    var labelFraction = 0.34 + slot * 0.18;
                    TryAddLineLabel(
                        scene,
                        $"{enthalpy:0}",
                        labelSegment,
                        labelFraction,
                        -3 * scale,
                        5.7 * scale,
                        Enthalpy,
                        false,
                        scale);
                }
            }
        }

        DrawEnthalpyScale(
            scene,
            settings,
            pressure,
            scale,
            scaleMaxTemperature,
            scaleMinEnthalpy,
            scaleMaxEnthalpy,
            x,
            y);
        return count;
    }

    private void DrawEnthalpyScale(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        double scaleMaxTemperature,
        double scaleMinEnthalpy,
        double scaleMaxEnthalpy,
        Func<double, double> x,
        Func<double, double> y)
    {
        var subdivision = settings.DryBulbGridIncrementF <= 1.001
            ? 0.2
            : settings.DryBulbGridIncrementF <= 2.001 ? 1.0 : 5.0;
        var firstTick = Math.Ceiling(scaleMinEnthalpy / subdivision) * subdivision;
        var lastTick = Math.Floor(scaleMaxEnthalpy / subdivision) * subdivision;
        var bases = new List<(double Enthalpy, double Temperature, ScenePoint Boundary)>();
        var subdivisionCount = (int)Math.Round((lastTick - firstTick) / subdivision);
        for (var index = 0; index <= subdivisionCount; index++)
        {
            var enthalpy = Math.Round(firstTick + index * subdivision, 6);
            var temperature = FindTemperatureAtSaturationEnthalpy(
                settings.MinDryBulbF,
                scaleMaxTemperature,
                pressure,
                enthalpy);
            var boundary = new ScenePoint(x(temperature), y(SaturatedGrains(temperature, pressure)));
            bases.Add((enthalpy, temperature, boundary));
        }

        if (bases.Count < 2)
            return;

        // Establish one straight ruler from exact endpoints on the first and last
        // constant-enthalpy continuations. Every intermediate enthalpy curve is
        // then solved to its intersection with this same straight line.
        var firstGuide = BuildEnthalpyScaleExtension(
            bases[0].Enthalpy,
            bases[0].Temperature,
            25 * scale,
            x,
            y);
        var lastGuide = BuildEnthalpyScaleExtension(
            bases[^1].Enthalpy,
            bases[^1].Temperature,
            25 * scale,
            x,
            y);
        var axisStart = firstGuide[^1];
        var axisEnd = lastGuide[^1];
        if (!TryClipLineToRect(axisStart, axisEnd, scene.PlotBounds, out var visibleAxisStart, out var visibleAxisEnd))
            return;

        var ticks = new List<(double Enthalpy, ScenePoint Boundary, ScenePoint AxisPoint)>();
        foreach (var basis in bases)
        {
            var extension = BuildEnthalpyExtensionToAxis(
                basis.Enthalpy,
                basis.Temperature,
                axisStart,
                axisEnd,
                x,
                y);
            var fiveBtu = IsMultiple(basis.Enthalpy, 5);
            var wholeBtu = IsMultiple(basis.Enthalpy, 1);
            var visibleExtension = ClipPolylineToRect(extension, scene.PlotBounds);
            if (visibleExtension.Count >= 2)
            {
                scene.Add(new ScenePolyline(
                    visibleExtension,
                    Enthalpy,
                    (fiveBtu ? 0.78 : wholeBtu ? 0.42 : 0.20) * scale,
                    fiveBtu || wholeBtu ? null : [0.65, 1.55]));
            }
            if (ContainsPoint(scene.PlotBounds, extension[^1]))
                ticks.Add((basis.Enthalpy, basis.Boundary, extension[^1]));
        }

        scene.Add(new SceneLine(visibleAxisStart, visibleAxisEnd, Enthalpy, 1.2 * scale));
        var (_, axisOutwardBase, axisAngle) = StraightAxisDirections(axisStart, axisEnd);

        for (var index = 0; index < ticks.Count; index++)
        {
            var tick = ticks[index];
            var outward = axisOutwardBase;
            var awayFromSaturation = new ScenePoint(
                tick.AxisPoint.X - tick.Boundary.X,
                tick.AxisPoint.Y - tick.Boundary.Y);
            if (Dot(outward, awayFromSaturation) < 0)
                outward = new ScenePoint(-outward.X, -outward.Y);

            var fiveBtu = IsMultiple(tick.Enthalpy, 5);
            var wholeBtu = IsMultiple(tick.Enthalpy, 1);
            var tickLength = (fiveBtu ? 4.5 : wholeBtu ? 3.0 : 1.6) * scale;
            var tickStart = Move(tick.AxisPoint, outward, (fiveBtu ? -2.0 : -1.0) * scale);
            var tickEnd = Move(tick.AxisPoint, outward, tickLength);
            if (TryClipLineToRect(tickStart, tickEnd, scene.PlotBounds, out var visibleTickStart, out var visibleTickEnd) &&
                Distance(visibleTickStart, visibleTickEnd) > 0.1 * scale)
            {
                scene.Add(new SceneLine(
                    visibleTickStart,
                    visibleTickEnd,
                    Enthalpy,
                    (fiveBtu ? 0.9 : wholeBtu ? 0.52 : 0.26) * scale));
            }
            if (fiveBtu)
            {
                var label = $"{tick.Enthalpy:0}";
                var labelPosition = Move(tick.AxisPoint, outward, 8.0 * scale);
                if (Contains(scene.PlotBounds, EstimateTextBounds(label, labelPosition, 6.2 * scale, axisAngle, 0.8 * scale)))
                {
                    scene.Add(new SceneText(
                        label,
                        labelPosition,
                        6.2 * scale,
                        Enthalpy,
                        true,
                        TextAnchor.Middle,
                        axisAngle));
                }
            }
        }

        var majorTicks = ticks.Where(tick => IsMultiple(tick.Enthalpy, 5)).ToList();
        if (ticks.Count == 0)
            return;
        var titleTick = majorTicks.Count > 0 ? majorTicks[majorTicks.Count / 2] : ticks[ticks.Count / 2];
        var titleOutward = axisOutwardBase;
        var titleAway = new ScenePoint(
            titleTick.AxisPoint.X - titleTick.Boundary.X,
            titleTick.AxisPoint.Y - titleTick.Boundary.Y);
        if (Dot(titleOutward, titleAway) < 0)
            titleOutward = new ScenePoint(-titleOutward.X, -titleOutward.Y);
        const string title = "ENTHALPY - BTU / LB DRY AIR";
        var titlePosition = Move(titleTick.AxisPoint, titleOutward, 22 * scale);
        if (Contains(scene.PlotBounds, EstimateTextBounds(title, titlePosition, 7.0 * scale, axisAngle, 0.8 * scale)))
        {
            scene.Add(new SceneText(
                title,
                titlePosition,
                7.0 * scale,
                Enthalpy,
                true,
                TextAnchor.Middle,
                axisAngle));
        }
    }

    private List<ScenePoint> BuildEnthalpyExtensionToAxis(
        double enthalpy,
        double saturationTemperature,
        ScenePoint axisStart,
        ScenePoint axisEnd,
        Func<double, double> x,
        Func<double, double> y)
    {
        ScenePoint PointAt(double temperature)
        {
            var ratio = _psychrometrics.GetHumRatioFromEnthalpyAndTDryBulb(enthalpy, temperature);
            return new ScenePoint(x(temperature), y(ratio * GrainsPerPound));
        }

        var axisVector = new ScenePoint(axisEnd.X - axisStart.X, axisEnd.Y - axisStart.Y);
        double SideAt(double temperature)
        {
            var point = PointAt(temperature);
            return Cross(
                new ScenePoint(point.X - axisStart.X, point.Y - axisStart.Y),
                axisVector);
        }

        var boundarySide = SideAt(saturationTemperature);
        var highDelta = 0.5;
        var highSide = SideAt(saturationTemperature - highDelta);
        while (Math.Sign(highSide) == Math.Sign(boundarySide) && highDelta < 80)
        {
            highDelta *= 1.6;
            highSide = SideAt(saturationTemperature - highDelta);
        }
        if (Math.Sign(highSide) == Math.Sign(boundarySide))
            throw new InvalidOperationException("Unable to intersect an enthalpy continuation with the straight enthalpy scale.");

        var lowDelta = 0.0;
        for (var iteration = 0; iteration < 60; iteration++)
        {
            var middleDelta = (lowDelta + highDelta) / 2;
            var middleSide = SideAt(saturationTemperature - middleDelta);
            if (Math.Sign(middleSide) == Math.Sign(boundarySide))
                lowDelta = middleDelta;
            else
                highDelta = middleDelta;
        }

        var endTemperature = saturationTemperature - (lowDelta + highDelta) / 2;
        var points = new List<ScenePoint>();
        const int segments = 8;
        for (var index = 0; index <= segments; index++)
        {
            var temperature = saturationTemperature +
                (endTemperature - saturationTemperature) * index / segments;
            points.Add(PointAt(temperature));
        }
        return points;
    }

    private List<ScenePoint> BuildEnthalpyScaleExtension(
        double enthalpy,
        double saturationTemperature,
        double targetLength,
        Func<double, double> x,
        Func<double, double> y)
    {
        ScenePoint PointAt(double temperature)
        {
            var ratio = _psychrometrics.GetHumRatioFromEnthalpyAndTDryBulb(enthalpy, temperature);
            return new ScenePoint(x(temperature), y(ratio * GrainsPerPound));
        }

        var boundary = PointAt(saturationTemperature);
        var highDelta = 0.5;
        while (Distance(boundary, PointAt(saturationTemperature - highDelta)) < targetLength && highDelta < 40)
            highDelta *= 1.7;

        var lowDelta = 0.0;
        for (var iteration = 0; iteration < 50; iteration++)
        {
            var middleDelta = (lowDelta + highDelta) / 2;
            if (Distance(boundary, PointAt(saturationTemperature - middleDelta)) < targetLength)
                lowDelta = middleDelta;
            else
                highDelta = middleDelta;
        }

        var endTemperature = saturationTemperature - (lowDelta + highDelta) / 2;
        var points = new List<ScenePoint>();
        const int segments = 8;
        for (var index = 0; index <= segments; index++)
        {
            var temperature = saturationTemperature +
                (endTemperature - saturationTemperature) * index / segments;
            points.Add(PointAt(temperature));
        }
        return points;
    }

    private int DrawSpecificVolume(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        var samples = new List<double>();
        foreach (var temperature in Range(settings.MinDryBulbF, settings.MaxDryBulbF, 2))
        {
            var maxRatio = Math.Min(
                SaturatedGrains(temperature, pressure),
                settings.MaxHumidityGrainsPerLb) / GrainsPerPound;
            samples.Add(_psychrometrics.GetMoistAirVolume(temperature, 0, pressure));
            samples.Add(_psychrometrics.GetMoistAirVolume(temperature, maxRatio, pressure));
        }

        var first = Math.Ceiling(samples.Min() * 2) / 2;
        var last = Math.Floor(samples.Max() * 2) / 2;
        var count = 0;
        for (var volume = first; volume <= last + 0.001; volume += 0.5)
        {
            var fixedVolume = volume;
            var segments = SampleCurve(settings, x, y, temperature =>
            {
                var maxRatio = Math.Min(
                    SaturatedGrains(temperature, pressure),
                    settings.MaxHumidityGrainsPerLb) / GrainsPerPound;
                var dryVolume = _psychrometrics.GetMoistAirVolume(temperature, 0, pressure);
                var wetVolume = _psychrometrics.GetMoistAirVolume(temperature, maxRatio, pressure);
                if (fixedVolume < dryVolume || fixedVolume > wetVolume)
                    return null;

                var low = 0.0;
                var high = maxRatio;
                for (var iteration = 0; iteration < 50; iteration++)
                {
                    var middle = (low + high) / 2;
                    if (_psychrometrics.GetMoistAirVolume(temperature, middle, pressure) < fixedVolume)
                        low = middle;
                    else
                        high = middle;
                }
                return ((low + high) / 2) * GrainsPerPound;
            });

            foreach (var segment in segments)
            {
                scene.Add(new ScenePolyline(segment, SpecificVolume, 0.45 * scale, [1.5, 2]));
                count++;
            }

            var labelSegment = segments.OrderByDescending(segment => segment.Count).FirstOrDefault();
            if (labelSegment is { Count: > 12 })
            {
                var slot = Math.Abs((int)Math.Round(volume * 2.0)) % 3;
                var labelFraction = 0.32 + slot * 0.20;
                TryAddLineLabel(
                    scene,
                    $"{volume:0.0}",
                    labelSegment,
                    labelFraction,
                    3 * scale,
                    5.7 * scale,
                    SpecificVolume,
                    false,
                    scale);
            }
        }
        return count;
    }

    private void DrawAxesAndTitles(
        ChartScene scene,
        ChartSettings settings,
        double scale,
        SceneRect plot,
        Func<double, double> x,
        Func<double, double> y)
    {
        scene.Add(new SceneText(
            "PSYCHROMETRIC CHART - IP UNITS",
            new ScenePoint(scene.PageWidth / 2, 25 * scale),
            14.5 * scale,
            Ink,
            true,
            TextAnchor.Middle));
        scene.Add(new SceneText(
            $"Elevation {settings.ElevationFeet:N0} ft  |  {settings.PaperName} {settings.PaperWidthInches:0.##} x {settings.PaperHeightInches:0.##} in  |  {settings.DryBulbGridIncrementF:0} F grid",
            new ScenePoint(scene.PageWidth / 2, 38 * scale),
            7.2 * scale,
            Muted,
            false,
            TextAnchor.Middle));

        scene.Add(new SceneText(
            "DRY-BULB TEMPERATURE (deg F)",
            new ScenePoint(plot.X + plot.Width / 2, plot.Y + plot.Height + 31 * scale),
            8.2 * scale,
            Ink,
            true,
            TextAnchor.Middle));
        scene.Add(new SceneRectangle(plot, null, Ink, 0.9 * scale));

        // Explicit origin marks keep custom ranges readable even when they do not start at a round number.
        scene.Add(new SceneText($"{settings.MinDryBulbF:0.#}", new ScenePoint(x(settings.MinDryBulbF), plot.Y + plot.Height + 15 * scale), 7.2 * scale, Ink, false, TextAnchor.Middle));
        scene.Add(new SceneText($"{settings.MaxDryBulbF:0.#}", new ScenePoint(x(settings.MaxDryBulbF), plot.Y + plot.Height + 15 * scale), 7.2 * scale, Ink, false, TextAnchor.Middle));
    }

    private void DrawLegend(ChartScene scene, ChartSettings settings, double scale, SceneRect plot)
    {
        var items = new List<(string Name, SceneColor Color, double[]? Dash)>();
        if (settings.ShowRelativeHumidity) items.Add(("Relative humidity", RelativeHumidity, null));
        if (settings.ShowWetBulb) items.Add(("Wet bulb (deg F)", WetBulb, [1.2, 1.9]));
        if (settings.ShowEnthalpy) items.Add(("Enthalpy (Btu/lb)", Enthalpy, null));
        if (settings.ShowSpecificVolume) items.Add(("Specific volume (ft3/lb)", SpecificVolume, [1.5, 2]));

        var x = plot.X + 8 * scale;
        var y = plot.Y + 11 * scale;
        foreach (var item in items)
        {
            scene.Add(new SceneLine(new ScenePoint(x, y), new ScenePoint(x + 17 * scale, y), item.Color, 1.1 * scale, item.Dash));
            scene.Add(new SceneText(item.Name, new ScenePoint(x + 21 * scale, y + 2.2 * scale), 6.1 * scale, item.Color));
            x += (item.Name.Length * 3.4 + 34) * scale;
        }
    }

    private void DrawStatePoints(
        ChartScene scene,
        ChartSettings settings,
        double pressure,
        double scale,
        Func<double, double> x,
        Func<double, double> y)
    {
        foreach (var point in settings.StatePoints)
        {
            if (point.DryBulbF < settings.MinDryBulbF || point.DryBulbF > settings.MaxDryBulbF)
                continue;
            var grains = _psychrometrics.GetHumRatioFromRelHum(
                point.DryBulbF,
                point.RelativeHumidityPercent / 100.0,
                pressure) * GrainsPerPound;
            if (grains < 0 || grains > settings.MaxHumidityGrainsPerLb)
                continue;

            var center = new ScenePoint(x(point.DryBulbF), y(grains));
            scene.Add(new SceneCircle(center, 3.3 * scale, PointFill, Ink, 0.75 * scale));
            scene.Add(new SceneText(
                point.Label,
                new ScenePoint(center.X + 5 * scale, center.Y - 5 * scale),
                6.7 * scale,
                Ink,
                true));
        }
    }

    private void ApplyPalette(ChartPalette palette)
    {
        Ink = SceneColor.FromHex(palette.Ink);
        Muted = SceneColor.FromHex(palette.MutedText);
        Grid = SceneColor.FromHex(palette.MinorGrid);
        GridMajor = SceneColor.FromHex(palette.MajorGrid);
        Paper = SceneColor.FromHex(palette.Paper);
        PlotFill = SceneColor.FromHex(palette.PlotBackground);
        ValidFill = SceneColor.FromHex(palette.ValidRegion);
        Saturation = SceneColor.FromHex(palette.Saturation);
        RelativeHumidity = SceneColor.FromHex(palette.RelativeHumidity);
        WetBulb = SceneColor.FromHex(palette.WetBulb);
        Enthalpy = SceneColor.FromHex(palette.Enthalpy);
        SpecificVolume = SceneColor.FromHex(palette.SpecificVolume);
        PointFill = SceneColor.FromHex(palette.StatePoint);
    }

    private bool TryAddLineLabel(
        ChartScene scene,
        string text,
        IReadOnlyList<ScenePoint> segment,
        double desiredFraction,
        double normalOffset,
        double fontSize,
        SceneColor color,
        bool bold,
        double scale)
    {
        double[] shifts = [0, 0.12, -0.12, 0.24, -0.24, 0.34, -0.34];
        foreach (var fraction in shifts
                     .Select(shift => Math.Clamp(desiredFraction + shift, 0.14, 0.86))
                     .Distinct())
        {
            var index = Math.Clamp((int)(segment.Count * fraction), 3, segment.Count - 4);
            var angle = TangentAngle(segment, index);
            var position = OffsetNormal(segment[index], angle, normalOffset);
            var bounds = EstimateTextBounds(text, position, fontSize, angle, 2.8 * scale);

            if (!Contains(scene.PlotBounds, bounds) || _lineLabelBounds.Any(existing => Intersects(existing, bounds)))
                continue;

            scene.Add(new SceneText(
                text,
                position,
                fontSize,
                color,
                bold,
                TextAnchor.Middle,
                angle));
            _lineLabelBounds.Add(bounds);
            return true;
        }

        return false;
    }

    private static SceneRect EstimateTextBounds(
        string text,
        ScenePoint center,
        double fontSize,
        double angleDegrees,
        double padding)
    {
        var width = Math.Max(fontSize * 1.5, text.Length * fontSize * 0.56);
        var height = fontSize * 1.25;
        var radians = angleDegrees * Math.PI / 180.0;
        var rotatedWidth = Math.Abs(width * Math.Cos(radians)) + Math.Abs(height * Math.Sin(radians));
        var rotatedHeight = Math.Abs(width * Math.Sin(radians)) + Math.Abs(height * Math.Cos(radians));
        return new SceneRect(
            center.X - rotatedWidth / 2 - padding,
            center.Y - rotatedHeight / 2 - padding,
            rotatedWidth + 2 * padding,
            rotatedHeight + 2 * padding);
    }

    private static bool Contains(SceneRect outer, SceneRect inner)
        => inner.X >= outer.X &&
           inner.Y >= outer.Y &&
           inner.X + inner.Width <= outer.X + outer.Width &&
           inner.Y + inner.Height <= outer.Y + outer.Height;

    private static bool ContainsPoint(SceneRect bounds, ScenePoint point, double tolerance = 0.001)
        => point.X >= bounds.X - tolerance &&
           point.X <= bounds.X + bounds.Width + tolerance &&
           point.Y >= bounds.Y - tolerance &&
           point.Y <= bounds.Y + bounds.Height + tolerance;

    private static List<ScenePoint> ClipPolylineToRect(IReadOnlyList<ScenePoint> points, SceneRect bounds)
    {
        var clipped = new List<ScenePoint>();
        for (var index = 1; index < points.Count; index++)
        {
            if (!TryClipLineToRect(points[index - 1], points[index], bounds, out var start, out var end))
                continue;
            if (clipped.Count == 0 || Distance(clipped[^1], start) > 0.001)
                clipped.Add(start);
            if (clipped.Count == 0 || Distance(clipped[^1], end) > 0.001)
                clipped.Add(end);
        }
        return clipped;
    }

    private static bool TryClipLineToRect(
        ScenePoint start,
        ScenePoint end,
        SceneRect bounds,
        out ScenePoint clippedStart,
        out ScenePoint clippedEnd)
    {
        var t0 = 0.0;
        var t1 = 1.0;
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;

        bool Clip(double p, double q)
        {
            if (Math.Abs(p) < 1e-12)
                return q >= 0;
            var ratio = q / p;
            if (p < 0)
            {
                if (ratio > t1)
                    return false;
                if (ratio > t0)
                    t0 = ratio;
            }
            else
            {
                if (ratio < t0)
                    return false;
                if (ratio < t1)
                    t1 = ratio;
            }
            return true;
        }

        var visible = Clip(-dx, start.X - bounds.X) &&
                      Clip(dx, bounds.X + bounds.Width - start.X) &&
                      Clip(-dy, start.Y - bounds.Y) &&
                      Clip(dy, bounds.Y + bounds.Height - start.Y);
        if (!visible)
        {
            clippedStart = start;
            clippedEnd = start;
            return false;
        }

        clippedStart = new ScenePoint(start.X + t0 * dx, start.Y + t0 * dy);
        clippedEnd = new ScenePoint(start.X + t1 * dx, start.Y + t1 * dy);
        return true;
    }

    private static bool Intersects(SceneRect left, SceneRect right)
        => left.X < right.X + right.Width &&
           left.X + left.Width > right.X &&
           left.Y < right.Y + right.Height &&
           left.Y + left.Height > right.Y;

    private List<List<ScenePoint>> SampleCurve(
        ChartSettings settings,
        Func<double, double> x,
        Func<double, double> y,
        Func<double, double?> grainsAtTemperature)
    {
        var segments = new List<List<ScenePoint>>();
        var current = new List<ScenePoint>();
        foreach (var temperature in Range(settings.MinDryBulbF, settings.MaxDryBulbF, 0.5))
        {
            double? grains;
            try
            {
                grains = grainsAtTemperature(temperature);
            }
            catch (ArgumentException)
            {
                grains = null;
            }

            if (grains is >= 0 && grains <= settings.MaxHumidityGrainsPerLb && double.IsFinite(grains.Value))
            {
                current.Add(new ScenePoint(x(temperature), y(grains.Value)));
            }
            else if (current.Count > 1)
            {
                segments.Add(current);
                current = [];
            }
            else
            {
                current.Clear();
            }
        }

        if (current.Count > 1)
            segments.Add(current);
        return segments;
    }

    private double SaturatedGrains(double temperature, double pressure)
        => Math.Max(0, _psychrometrics.GetSatHumRatio(temperature, pressure) * GrainsPerPound);

    private double FindTemperatureAtSaturationGrains(ChartSettings settings, double pressure, double grains)
    {
        if (grains <= SaturatedGrains(settings.MinDryBulbF, pressure))
            return settings.MinDryBulbF;
        if (grains >= SaturatedGrains(settings.MaxDryBulbF, pressure))
            return settings.MaxDryBulbF;

        var low = settings.MinDryBulbF;
        var high = settings.MaxDryBulbF;
        for (var iteration = 0; iteration < 60; iteration++)
        {
            var middle = (low + high) / 2;
            if (SaturatedGrains(middle, pressure) < grains)
                low = middle;
            else
                high = middle;
        }
        return (low + high) / 2;
    }

    private double FindTemperatureAtSaturationEnthalpy(
        double minimumTemperature,
        double maximumTemperature,
        double pressure,
        double enthalpy)
    {
        var low = minimumTemperature;
        var high = maximumTemperature;
        for (var iteration = 0; iteration < 60; iteration++)
        {
            var middle = (low + high) / 2;
            if (_psychrometrics.GetSatAirEnthalpy(middle, pressure) < enthalpy)
                low = middle;
            else
                high = middle;
        }
        return (low + high) / 2;
    }

    private (ScenePoint Tangent, ScenePoint Outward, double AngleDegrees) SaturationDirections(
        ChartSettings settings,
        double pressure,
        double temperature,
        Func<double, double> x,
        Func<double, double> y)
    {
        var beforeTemperature = Math.Max(settings.MinDryBulbF, temperature - 0.25);
        var afterTemperature = Math.Min(settings.MaxDryBulbF, temperature + 0.25);
        var before = new ScenePoint(x(beforeTemperature), y(SaturatedGrains(beforeTemperature, pressure)));
        var after = new ScenePoint(x(afterTemperature), y(SaturatedGrains(afterTemperature, pressure)));
        var dx = after.X - before.X;
        var dy = after.Y - before.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var tangent = new ScenePoint(dx / length, dy / length);
        var outward = new ScenePoint(tangent.Y, -tangent.X);
        var angle = Math.Atan2(tangent.Y, tangent.X) * 180.0 / Math.PI;
        return (tangent, outward, angle);
    }

    private static ScenePoint Move(ScenePoint point, ScenePoint direction, double distance)
        => new(point.X + direction.X * distance, point.Y + direction.Y * distance);

    private static (ScenePoint Tangent, ScenePoint Outward, double AngleDegrees) StraightAxisDirections(
        ScenePoint start,
        ScenePoint end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var tangent = new ScenePoint(dx / length, dy / length);
        var outward = new ScenePoint(tangent.Y, -tangent.X);
        var angle = Math.Atan2(tangent.Y, tangent.X) * 180.0 / Math.PI;
        return (tangent, outward, angle);
    }

    private static double Dot(ScenePoint left, ScenePoint right)
        => left.X * right.X + left.Y * right.Y;

    private static double Cross(ScenePoint left, ScenePoint right)
        => left.X * right.Y - left.Y * right.X;

    private static double Distance(ScenePoint left, ScenePoint right)
    {
        var dx = right.X - left.X;
        var dy = right.Y - left.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static IEnumerable<double> Range(double start, double end, double step)
    {
        var count = (int)Math.Ceiling((end - start) / step);
        for (var index = 0; index <= count; index++)
            yield return Math.Min(start + index * step, end);
    }

    private static bool IsMultiple(double value, double divisor)
        => Math.Abs(value / divisor - Math.Round(value / divisor)) < 0.0001;

    private static double TangentAngle(IReadOnlyList<ScenePoint> points, int index)
    {
        var before = points[Math.Max(0, index - 2)];
        var after = points[Math.Min(points.Count - 1, index + 2)];
        return Math.Atan2(after.Y - before.Y, after.X - before.X) * 180.0 / Math.PI;
    }

    private static ScenePoint OffsetNormal(ScenePoint point, double angleDegrees, double distance)
    {
        var radians = angleDegrees * Math.PI / 180.0;
        return new ScenePoint(point.X - Math.Sin(radians) * distance, point.Y + Math.Cos(radians) * distance);
    }
}
