using System.Text.Json;
using PsychroPrint.Models;

namespace PsychroPrint.Services;

public sealed class ColorPresetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public ColorPresetStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public static ColorPresetStore CreateDefault()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PsychroPrint");
        return new ColorPresetStore(Path.Combine(folder, "color-presets.json"));
    }

    public Dictionary<string, ChartPalette> Load()
    {
        if (!File.Exists(FilePath))
            return new Dictionary<string, ChartPalette>(StringComparer.OrdinalIgnoreCase);

        var saved = JsonSerializer.Deserialize<Dictionary<string, ChartPalette>>(
            File.ReadAllText(FilePath),
            JsonOptions) ?? [];
        var valid = new Dictionary<string, ChartPalette>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, palette) in saved)
        {
            if (string.IsNullOrWhiteSpace(name) || palette is null)
                continue;
            palette.Validate();
            valid[name.Trim()] = palette;
        }
        return valid;
    }

    public void Save(IReadOnlyDictionary<string, ChartPalette> presets)
    {
        foreach (var palette in presets.Values)
            palette.Validate();

        var folder = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrWhiteSpace(folder))
            Directory.CreateDirectory(folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(presets, JsonOptions));
    }
}
