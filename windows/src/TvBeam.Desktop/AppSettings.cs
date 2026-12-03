using System.IO;
using System.Text.Json;
using TvBeam.Core;

namespace TvBeam.Desktop;

public sealed class AppSettings
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TV Beam", "settings.json");

    public Quality Quality { get; set; } = Quality.Balanced;
    public bool Audio { get; set; } = true;
    public string? Screen { get; set; }
    public string? ManualHost { get; set; }

    /// <summary>Encoder found by the last probe, valid while <see cref="EncoderStamp"/> matches FFmpeg.</summary>
    public string? Encoder { get; set; }
    public string? EncoderStamp { get; set; }

    /// <summary>Capture method that worked last time; tried first so a failing GPU path costs no time.</summary>
    public string? Capture { get; set; }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception)
        {
            // Broken file: start with defaults.
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Settings are a convenience only.
        }
    }
}
