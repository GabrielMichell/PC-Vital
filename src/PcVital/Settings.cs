using System.Text.Json;

namespace PcVital;

/// <summary>Configurações do app, salvas em %AppData%\PcVital\settings.json.</summary>
public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public string Theme { get; set; } = "Escuro";       // Escuro | Claro
    public string Accent { get; set; } = "Roxo";        // Roxo | Rosa | Ciano | Verde | Laranja
    public int IntervalMs { get; set; } = 1000;
    public bool AlertsEnabled { get; set; } = true;
    public int AlertTempC { get; set; } = 92;
    public bool AlertSound { get; set; }
    public bool Fahrenheit { get; set; }
    public bool CheckUpdates { get; set; } = true;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PcVital", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public Color AccentColor => Accent switch
    {
        "Rosa" => Color.FromArgb(244, 114, 182),
        "Ciano" => Color.FromArgb(34, 211, 238),
        "Verde" => Color.FromArgb(63, 185, 80),
        "Laranja" => Color.FromArgb(240, 136, 62),
        _ => Color.FromArgb(168, 85, 247)
    };
}
