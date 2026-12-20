using System.IO;
using System.Text.Json;
using CurPlay.Models;

namespace CurPlay.Services;

public sealed class SettingsService
{
    private readonly string _settingsDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CurPlay");

    private string SettingsFilePath => Path.Combine(_settingsDirectory, "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsFilePath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            // A damaged settings file must not prevent the application from starting.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(_settingsDirectory);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsFilePath, json);
    }

    public static bool IsValidEts2Directory(string? path, out string message)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            message = "Указанная папка не существует.";
            return false;
        }

        var hasBaseArchive = File.Exists(Path.Combine(path, "base.scs"));
        var hasGameBinary = Directory.Exists(Path.Combine(path, "bin", "win_x64"))
            || Directory.Exists(Path.Combine(path, "bin", "win_x86"));

        if (!hasBaseArchive || !hasGameBinary)
        {
            message = "Не удалось распознать папку ETS2. Выбери корневую папку игры, где находятся base.scs и папка bin.";
            return false;
        }

        message = "Папка ETS2 распознана.";
        return true;
    }
}
