using System.Text.Json;

namespace KanColleHourlyNotifier;

/// <summary>
/// Persists user preferences to a JSON file next to the executable.
/// </summary>
public class SettingsManager
{
    private static readonly string SettingsPath = Path.Combine(
        AppContext.BaseDirectory, "settings.json");

    public string SelectedShip { get; set; } = string.Empty;
    public bool IsMuted { get; set; } = false;

    /// <summary>Idle voice line interval in minutes. 0 = disabled.</summary>
    public int IdleIntervalMinutes { get; set; } = 30;

    /// <summary>Playback volume 0–100.</summary>
    public int Volume { get; set; } = 100;

    public SettingsManager() { }

    public static SettingsManager Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<SettingsManager>(json)
                       ?? new SettingsManager();
            }
        }
        catch
        {
            // Corrupt or unreadable — fall back to defaults.
        }

        return new SettingsManager();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Best-effort — non-fatal if we can't persist.
        }
    }
}
