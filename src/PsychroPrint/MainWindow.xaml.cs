using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PsychroPrint.Models;
using PsychroPrint.Rendering;
using PsychroPrint.Services;
using Forms = System.Windows.Forms;

namespace PsychroPrint;

public partial class MainWindow : Window
{
    private const double GrainsPerPound = 7000.0;
    private readonly PsychrometricChartBuilder _chartBuilder = new();
    private readonly ObservableCollection<StatePoint> _statePoints = [];
    private readonly ColorPresetStore _colorPresetStore = ColorPresetStore.CreateDefault();
    private readonly Dictionary<string, ChartPalette> _userColorPresets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (TextBox HexBox, Button Swatch)> _colorControls = new(StringComparer.Ordinal);
    private ChartBuildResult? _currentResult;
    private ChartSettings? _currentSettings;
    private bool _changingColorPreset;
    private HumidityRatioUnit _displayedHumidityRatioUnit = HumidityRatioUnit.GrainsPerPound;

    private sealed record PaletteField(
        string Key,
        string Label,
        Func<ChartPalette, string> Get,
        Func<ChartPalette, string, ChartPalette> Set);

    private static IReadOnlyList<PaletteField> PaletteFields { get; } =
    [
        new(nameof(ChartPalette.Ink), "Axes and primary text", palette => palette.Ink, (palette, value) => palette with { Ink = value }),
        new(nameof(ChartPalette.MutedText), "Secondary text", palette => palette.MutedText, (palette, value) => palette with { MutedText = value }),
        new(nameof(ChartPalette.MinorGrid), "Minor grid", palette => palette.MinorGrid, (palette, value) => palette with { MinorGrid = value }),
        new(nameof(ChartPalette.MajorGrid), "Major grid", palette => palette.MajorGrid, (palette, value) => palette with { MajorGrid = value }),
        new(nameof(ChartPalette.Paper), "Paper", palette => palette.Paper, (palette, value) => palette with { Paper = value }),
        new(nameof(ChartPalette.PlotBackground), "Plot background", palette => palette.PlotBackground, (palette, value) => palette with { PlotBackground = value }),
        new(nameof(ChartPalette.ValidRegion), "Valid-air region", palette => palette.ValidRegion, (palette, value) => palette with { ValidRegion = value }),
        new(nameof(ChartPalette.Saturation), "Saturation curve", palette => palette.Saturation, (palette, value) => palette with { Saturation = value }),
        new(nameof(ChartPalette.RelativeHumidity), "Relative humidity", palette => palette.RelativeHumidity, (palette, value) => palette with { RelativeHumidity = value }),
        new(nameof(ChartPalette.WetBulb), "Wet bulb", palette => palette.WetBulb, (palette, value) => palette with { WetBulb = value }),
        new(nameof(ChartPalette.Enthalpy), "Enthalpy", palette => palette.Enthalpy, (palette, value) => palette with { Enthalpy = value }),
        new(nameof(ChartPalette.SpecificVolume), "Specific volume", palette => palette.SpecificVolume, (palette, value) => palette with { SpecificVolume = value }),
        new(nameof(ChartPalette.StatePoint), "State points", palette => palette.StatePoint, (palette, value) => palette with { StatePoint = value }),
    ];

    public MainWindow()
    {
        InitializeComponent();
        PaperCombo.ItemsSource = PaperSizeOption.Common;
        PaperCombo.SelectedIndex = 2;
        PointsList.ItemsSource = _statePoints;
        InitializeColorControls();
        WritePalette(ChartPalette.Engineering);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var (name, palette) in _colorPresetStore.Load())
                _userColorPresets[name] = palette;
            ReloadColorPresetNames("Engineering");
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Color presets could not be loaded: {exception.Message}";
            ReloadColorPresetNames("Engineering");
        }
        RefreshPreview(showErrors: true);
    }

    private void UpdatePreview_Click(object sender, RoutedEventArgs e) => RefreshPreview(showErrors: true);

    private void Input_LostKeyboardFocus(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshPreview(showErrors: false);
    }

    private void PageOption_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CustomSizePanel is not null)
            CustomSizePanel.IsEnabled = (PaperCombo.SelectedItem as PaperSizeOption)?.IsCustom == true;
        if (IsLoaded)
            RefreshPreview(showErrors: false);
    }

    private void HumidityRatioUnit_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HumidityRatioUnitCombo is null || MaxHumidityBox is null || MaxHumidityLabel is null)
            return;

        var selectedUnit = HumidityRatioUnitCombo.SelectedIndex == 1
            ? HumidityRatioUnit.PoundsPerPound
            : HumidityRatioUnit.GrainsPerPound;

        if (selectedUnit != _displayedHumidityRatioUnit && TryParseNumber(MaxHumidityBox, out var displayedMaximum))
        {
            var convertedMaximum = selectedUnit == HumidityRatioUnit.PoundsPerPound
                ? displayedMaximum / GrainsPerPound
                : displayedMaximum * GrainsPerPound;
            MaxHumidityBox.Text = selectedUnit == HumidityRatioUnit.PoundsPerPound
                ? convertedMaximum.ToString("0.########", CultureInfo.CurrentCulture)
                : convertedMaximum.ToString("0.##", CultureInfo.CurrentCulture);
        }

        _displayedHumidityRatioUnit = selectedUnit;
        MaxHumidityLabel.Text = selectedUnit == HumidityRatioUnit.PoundsPerPound
            ? "Max humidity ratio (lb/lb dry air)"
            : "Max humidity ratio (grains/lb dry air)";

        if (IsLoaded)
            RefreshPreview(showErrors: false);
    }

    private void DisplayOption_Click(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshPreview(showErrors: false);
    }

    private void InitializeColorControls()
    {
        foreach (var field in PaletteFields)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

            var label = new TextBlock
            {
                Text = field.Label,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("MutedBrush"),
                FontSize = 11,
            };
            var hexBox = new TextBox
            {
                Tag = field.Key,
                Margin = new Thickness(3, 0, 4, 0),
                Padding = new Thickness(4, 3, 4, 3),
                FontSize = 10.5,
                TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            hexBox.LostKeyboardFocus += ColorHex_LostKeyboardFocus;

            var swatch = new Button
            {
                Tag = field.Key,
                Margin = new Thickness(2, 0, 0, 0),
                Padding = new Thickness(0),
                MinHeight = 25,
                ToolTip = $"Choose {field.Label.ToLowerInvariant()} color",
            };
            swatch.Click += ColorSwatch_Click;

            Grid.SetColumn(hexBox, 1);
            Grid.SetColumn(swatch, 2);
            row.Children.Add(label);
            row.Children.Add(hexBox);
            row.Children.Add(swatch);
            ColorSettingsPanel.Children.Add(row);
            _colorControls[field.Key] = (hexBox, swatch);
        }
    }

    private void ColorHex_LostKeyboardFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || box.Tag is not string key)
            return;

        var value = NormalizeHex(box.Text);
        if (!ChartPalette.IsHexColor(value))
        {
            StatusText.Text = $"{PaletteFields.Single(field => field.Key == key).Label} must use #RRGGBB.";
            return;
        }

        box.Text = value;
        UpdateSwatch(key, value);
        if (IsLoaded)
            RefreshPreview(showErrors: false);
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key)
            return;

        var currentHex = NormalizeHex(_colorControls[key].HexBox.Text);
        var current = ChartPalette.IsHexColor(currentHex)
            ? System.Drawing.ColorTranslator.FromHtml(currentHex)
            : System.Drawing.Color.Black;
        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = current,
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK)
            return;

        var selected = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        _colorControls[key].HexBox.Text = selected;
        UpdateSwatch(key, selected);
        RefreshPreview(showErrors: false);
    }

    private void ApplyColors_Click(object sender, RoutedEventArgs e) => RefreshPreview(showErrors: true);

    private void ColorPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingColorPreset || ColorPresetCombo.SelectedItem is not string name)
            return;
        LoadColorPreset(name, showError: false);
    }

    private void LoadColorPreset_Click(object sender, RoutedEventArgs e)
        => LoadColorPreset(ColorPresetCombo.Text.Trim(), showError: true);

    private void SaveColorPreset_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = ColorPresetCombo.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Enter a name for the color preset.");
            if (name.Length > 60)
                throw new ArgumentException("Color preset names must be 60 characters or fewer.");
            if (ChartPalette.BuiltInPresets.ContainsKey(name))
                throw new ArgumentException("Built-in presets cannot be overwritten. Enter a new preset name.");
            if (_userColorPresets.ContainsKey(name) &&
                MessageBox.Show(
                    this,
                    $"Overwrite the saved preset '{name}'?",
                    "Overwrite color preset",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            _userColorPresets[name] = ReadPalette();
            _colorPresetStore.Save(_userColorPresets);
            ReloadColorPresetNames(name);
            StatusText.Text = $"Saved color preset '{name}'.";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Save color preset", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DeleteColorPreset_Click(object sender, RoutedEventArgs e)
    {
        var name = ColorPresetCombo.Text.Trim();
        if (!_userColorPresets.ContainsKey(name))
        {
            MessageBox.Show(this, "Select a saved custom preset to delete.", "Delete color preset", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(
                this,
                $"Delete the saved preset '{name}'?",
                "Delete color preset",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _userColorPresets.Remove(name);
        _colorPresetStore.Save(_userColorPresets);
        WritePalette(ChartPalette.Engineering);
        ReloadColorPresetNames("Engineering");
        RefreshPreview(showErrors: false);
        StatusText.Text = $"Deleted color preset '{name}'.";
    }

    private void LoadColorPreset(string name, bool showError)
    {
        if (ChartPalette.BuiltInPresets.TryGetValue(name, out var builtIn))
        {
            WritePalette(builtIn);
            if (IsLoaded)
                RefreshPreview(showErrors: false);
            return;
        }
        if (_userColorPresets.TryGetValue(name, out var saved))
        {
            WritePalette(saved);
            if (IsLoaded)
                RefreshPreview(showErrors: false);
            return;
        }
        if (showError)
            MessageBox.Show(this, $"No color preset named '{name}' was found.", "Load color preset", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ReloadColorPresetNames(string selectedName)
    {
        _changingColorPreset = true;
        ColorPresetCombo.Items.Clear();
        foreach (var name in ChartPalette.BuiltInPresets.Keys)
            ColorPresetCombo.Items.Add(name);
        foreach (var name in _userColorPresets.Keys.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase))
            ColorPresetCombo.Items.Add(name);
        ColorPresetCombo.SelectedItem = selectedName;
        ColorPresetCombo.Text = selectedName;
        _changingColorPreset = false;
    }

    private ChartPalette ReadPalette()
    {
        var palette = ChartPalette.Engineering;
        foreach (var field in PaletteFields)
        {
            var value = NormalizeHex(_colorControls[field.Key].HexBox.Text);
            palette = field.Set(palette, value);
        }
        palette.Validate();
        return palette;
    }

    private void WritePalette(ChartPalette palette)
    {
        foreach (var field in PaletteFields)
        {
            var value = field.Get(palette).ToUpperInvariant();
            _colorControls[field.Key].HexBox.Text = value;
            UpdateSwatch(field.Key, value);
        }
    }

    private void UpdateSwatch(string key, string value)
    {
        var color = (Color)ColorConverter.ConvertFromString(value);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _colorControls[key].Swatch.Background = brush;
    }

    private static string NormalizeHex(string value)
    {
        var normalized = value.Trim();
        if (!normalized.StartsWith('#'))
            normalized = $"#{normalized}";
        return normalized.ToUpperInvariant();
    }

    private void AddPoint_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var label = string.IsNullOrWhiteSpace(PointLabelBox.Text) ? $"P{_statePoints.Count + 1}" : PointLabelBox.Text.Trim();
            var dryBulb = ParseNumber(PointDryBulbBox, "State-point dry bulb");
            var rh = ParseNumber(PointRhBox, "State-point relative humidity");
            if (rh is <= 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(rh), "State-point relative humidity must be above 0% and no more than 100%.");

            _statePoints.Add(new StatePoint(label, dryBulb, rh));
            PointLabelBox.Text = $"P{_statePoints.Count + 1}";
            RefreshPreview(showErrors: true);
        }
        catch (Exception exception)
        {
            ShowInputError(exception);
        }
    }

    private void RemovePoint_Click(object sender, RoutedEventArgs e)
    {
        if (PointsList.SelectedItem is StatePoint point)
        {
            _statePoints.Remove(point);
            RefreshPreview(showErrors: false);
        }
    }

    private void ClearPoints_Click(object sender, RoutedEventArgs e)
    {
        _statePoints.Clear();
        RefreshPreview(showErrors: false);
    }

    private void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (!RefreshPreview(showErrors: true) || _currentResult is null || _currentSettings is null)
            return;

        var elevationToken = _currentSettings.ElevationFeet.ToString("0", CultureInfo.InvariantCulture).Replace('-', 'm');
        var dialog = new SaveFileDialog
        {
            Title = "Export vector psychrometric chart",
            Filter = "PDF document (*.pdf)|*.pdf",
            AddExtension = true,
            DefaultExt = ".pdf",
            FileName = $"Psychrometric_Chart_{elevationToken}ft_{_currentSettings.PaperWidthInches:0.##}x{_currentSettings.PaperHeightInches:0.##}.pdf",
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            PdfExporter.Export(_currentResult.Scene, dialog.FileName, "Psychrometric Chart - IP Units");
            StatusText.Text = $"Exported vector PDF: {dialog.FileName}";
            if (OpenAfterExportCheck.IsChecked == true)
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "PDF export failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (!RefreshPreview(showErrors: true) || _currentResult is null || _currentSettings is null)
            return;

        try
        {
            var dialog = new PrintDialog();
            dialog.PrintTicket.PageOrientation = _currentSettings.PaperWidthInches >= _currentSettings.PaperHeightInches
                ? PageOrientation.Landscape
                : PageOrientation.Portrait;
            dialog.PrintTicket.PageMediaSize = new PageMediaSize(
                Math.Min(_currentSettings.PaperWidthInches, _currentSettings.PaperHeightInches) * 96.0,
                Math.Max(_currentSettings.PaperWidthInches, _currentSettings.PaperHeightInches) * 96.0);

            if (dialog.ShowDialog() != true)
                return;

            var paginator = new SceneDocumentPaginator(_currentResult.Scene);
            dialog.PrintDocument(paginator, $"Psychrometric Chart - {_currentSettings.ElevationFeet:N0} ft");
            StatusText.Text = $"Sent chart to {dialog.PrintQueue?.FullName ?? "printer"}.";
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                this,
                $"The printer driver could not accept the selected page geometry.\n\n{exception.Message}\n\nExporting a PDF and printing it at Actual Size is a reliable alternative.",
                "Print failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private bool RefreshPreview(bool showErrors)
    {
        try
        {
            var settings = ReadSettings();
            var result = _chartBuilder.Build(settings);
            _currentSettings = settings;
            _currentResult = result;

            PreviewImage.Width = result.Scene.PageWidth;
            PreviewImage.Height = result.Scene.PageHeight;
            PreviewImage.Source = WpfSceneRenderer.CreateDrawingImage(result.Scene);
            PressureText.Text = $"{result.PressurePsia:0.000} psia / {result.PressureInHg:0.00} in. Hg";
            PageSummaryText.Text = $"{settings.PaperName} | {settings.PaperWidthInches:0.##} x {settings.PaperHeightInches:0.##} in | vector";
            StatusText.Text = $"Ready - {result.PsychrometricCurveCount:N0} curve segments generated at {settings.ElevationFeet:N0} ft.";
            return true;
        }
        catch (Exception exception)
        {
            StatusText.Text = exception.Message;
            if (showErrors)
                ShowInputError(exception);
            return false;
        }
    }

    private ChartSettings ReadSettings()
    {
        var selectedPaper = PaperCombo.SelectedItem as PaperSizeOption ?? PaperSizeOption.Common[2];
        var baseWidth = selectedPaper.IsCustom ? ParseNumber(CustomWidthBox, "Custom paper width") : selectedPaper.WidthInches;
        var baseHeight = selectedPaper.IsCustom ? ParseNumber(CustomHeightBox, "Custom paper height") : selectedPaper.HeightInches;
        var landscape = OrientationCombo.SelectedIndex == 1;
        var width = landscape ? Math.Max(baseWidth, baseHeight) : Math.Min(baseWidth, baseHeight);
        var height = landscape ? Math.Min(baseWidth, baseHeight) : Math.Max(baseWidth, baseHeight);
        var gridIncrement = GridIncrementCombo.SelectedIndex switch
        {
            1 => 2.0,
            2 => 5.0,
            _ => 1.0,
        };
        var humidityRatioUnit = HumidityRatioUnitCombo.SelectedIndex == 1
            ? HumidityRatioUnit.PoundsPerPound
            : HumidityRatioUnit.GrainsPerPound;
        var displayedMaximumHumidity = ParseNumber(MaxHumidityBox, "Maximum humidity ratio");
        var maximumHumidityGrains = humidityRatioUnit == HumidityRatioUnit.PoundsPerPound
            ? displayedMaximumHumidity * GrainsPerPound
            : displayedMaximumHumidity;

        return new ChartSettings
        {
            ElevationFeet = ParseNumber(ElevationBox, "Elevation"),
            MinDryBulbF = ParseNumber(MinTempBox, "Minimum dry-bulb temperature"),
            MaxDryBulbF = ParseNumber(MaxTempBox, "Maximum dry-bulb temperature"),
            MaxHumidityGrainsPerLb = maximumHumidityGrains,
            HumidityRatioUnit = humidityRatioUnit,
            DryBulbGridIncrementF = gridIncrement,
            PaperWidthInches = width,
            PaperHeightInches = height,
            PaperName = selectedPaper.Name,
            ShowRelativeHumidity = RelativeHumidityCheck.IsChecked == true,
            ShowWetBulb = WetBulbCheck.IsChecked == true,
            ShowEnthalpy = EnthalpyCheck.IsChecked == true,
            ShowSpecificVolume = SpecificVolumeCheck.IsChecked == true,
            Palette = ReadPalette(),
            StatePoints = _statePoints.ToArray(),
        };
    }

    private static double ParseNumber(TextBox textBox, string name)
    {
        if (TryParseNumber(textBox, out var value))
            return value;
        throw new FormatException($"{name} must be a number.");
    }

    private static bool TryParseNumber(TextBox textBox, out double value)
        => double.TryParse(textBox.Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value) ||
           double.TryParse(textBox.Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);

    private void ShowInputError(Exception exception)
        => MessageBox.Show(this, exception.Message, "Check chart settings", MessageBoxButton.OK, MessageBoxImage.Warning);
}
