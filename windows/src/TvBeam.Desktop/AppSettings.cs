using System.IO;
using System.Text.Json;
using TvBeam.Core;

namespace TvBeam.Desktop;

public sealed class AppSettings
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TV Beam", "settings.json");

    public Quality Quality { get; set; } = Quality.Balanced;
    /// <summary>Where the sound plays. Null in settings from before 1.3 (see <see cref="Audio"/>).</summary>
    public AudioOutput? Sound { get; set; }

    /// <summary>Until 1.2: on/off switch for sending sound. Off = the sound stays on the PC.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Audio { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public AudioOutput Output
    {
        get => Sound ?? (Audio == false ? AudioOutput.Pc : AudioOutput.Tv);
        set { Sound = value; Audio = null; }
    }

    /// <summary>Device ID of the speakers TV Beam muted for "Sound plays on: TV" (restored at the next start).</summary>
    public string? MutedSpeaker { get; set; }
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

    private static readonly object SaveLock = new();

    public void Save()
    {
        lock (SaveLock)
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
