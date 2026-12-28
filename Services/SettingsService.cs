using System.IO;
using System.Text.Json;
using CetakFotoStudio.Models;

namespace CetakFotoStudio.Services;

public class UserSettings
{
    public List<PhotoSizePreset> CustomPhotoSizes { get; set; } = [];
    public List<CanvasSizePreset> CustomCanvasSizes { get; set; } = [];
    public double DefaultMarginCm { get; set; } = 0.5;
    public double DefaultGapCm { get; set; } = 0.2;
    public MeasureUnit PreferredUnit { get; set; } = MeasureUnit.Cm;
    public string PhotoRoomApiKey { get; set; } = string.Empty;
    public bool IsDarkMode { get; set; } = false;
}

public static class SettingsService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string SettingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CetakFotoStudio");

    private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    public static UserSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<UserSettings>(json, JsonOpts) ?? new UserSettings();
            }
        }
        catch { }
        return new UserSettings();
    }

    public static void Save(UserSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch { }
    }
}
