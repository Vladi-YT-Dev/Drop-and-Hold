using System.IO;
using System.Text.Json;

namespace DropHold.Models;

public enum GraphicsPreset
{
    Eco,
    Balanced,
    Ultra,
    Custom
}

public sealed class GraphicsSettings
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DropHold");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "graphics_v3.json");

    public GraphicsPreset Preset { get; set; } = GraphicsPreset.Balanced;
    public int BlurRadius { get; set; } = 4;          // 2..12 (4 @ 1/3x = clean threshold blur)
    public int DownsampleFactor { get; set; } = 3;    // 2..8
    public double TintOpacity { get; set; } = 0.20;   // Solid black base blend (0.0..0.75)
    public int RefreshFps { get; set; } = 24;         // 0 (static), 12, 24, 30, 60
    public bool EnableShadow { get; set; } = true;

    public static GraphicsSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<GraphicsSettings>(json);
                if (loaded != null)
                {
                    loaded.Clamp();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults
        }

        return new GraphicsSettings();
    }

    public void Save()
    {
        try
        {
            Clamp();
            Directory.CreateDirectory(SettingsDir);
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Non-fatal
        }
    }

    public void ApplyPreset(GraphicsPreset preset)
    {
        Preset = preset;
        switch (preset)
        {
            case GraphicsPreset.Eco:
                BlurRadius = 3;
                DownsampleFactor = 5;
                TintOpacity = 0.20;
                RefreshFps = 0; // Capture on show/move only -> ~0% CPU/GPU
                EnableShadow = false;
                break;

            case GraphicsPreset.Balanced:
                BlurRadius = 4;
                DownsampleFactor = 3;
                TintOpacity = 0.20;
                RefreshFps = 24;
                EnableShadow = true;
                break;

            case GraphicsPreset.Ultra:
                BlurRadius = 5;
                DownsampleFactor = 2;
                TintOpacity = 0.18;
                RefreshFps = 60;
                EnableShadow = true;
                break;
        }
    }

    public void Clamp()
    {
        BlurRadius = Math.Clamp(BlurRadius, 2, 12);
        DownsampleFactor = Math.Clamp(DownsampleFactor, 2, 8);
        TintOpacity = Math.Clamp(TintOpacity, 0.0, 0.75);
        RefreshFps = RefreshFps switch
        {
            <= 0 => 0,
            <= 12 => 12,
            <= 24 => 24,
            <= 30 => 30,
            _ => 60
        };
    }

    public GraphicsSettings Clone() => new()
    {
        Preset = Preset,
        BlurRadius = BlurRadius,
        DownsampleFactor = DownsampleFactor,
        TintOpacity = TintOpacity,
        RefreshFps = RefreshFps,
        EnableShadow = EnableShadow
    };
}
