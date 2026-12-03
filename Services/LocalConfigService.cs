using System.IO;
using System.Text.Json;

namespace GVRemoteControl.Services;

public sealed class LocalConfig
{
    public string? CustomDatabasePath { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public string? WindowState { get; set; }
    public string? LastSelectedOuFilter { get; set; }
}

/// <summary>
/// Reads and writes per-workstation preferences (custom DB path, window geometry, last OU filter)
/// to %LocalAppData%\GVRemoteControl\local_config.json.
/// </summary>
public sealed class LocalConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _syncLock = new();

    public string ConfigFilePath { get; }
    public LocalConfig Current { get; private set; }

    public LocalConfigService(string? customConfigPath = null)
    {
        ConfigFilePath = string.IsNullOrWhiteSpace(customConfigPath)
            ? GetDefaultConfigPath()
            : customConfigPath;

        Current = LoadInternal();
    }

    public static string GetDefaultAppDataDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "GVRemoteControl");
    }

    public static string GetDefaultConfigPath() =>
        Path.Combine(GetDefaultAppDataDirectory(), "local_config.json");

    public static string GetDefaultDatabasePath() =>
        Path.Combine(GetDefaultAppDataDirectory(), "remote_admin.db");

    public LocalConfig Load()
    {
        lock (_syncLock)
        {
            Current = LoadInternal();
            return Current;
        }
    }

    public void Save(LocalConfig config)
    {
        lock (_syncLock)
        {
            Current = config;
            SaveInternal(config);
        }
    }

    public void Update(Action<LocalConfig> applyChanges)
    {
        lock (_syncLock)
        {
            applyChanges(Current);
            SaveInternal(Current);
        }
    }

    private LocalConfig LoadInternal()
    {
        try
        {
            if (!File.Exists(ConfigFilePath))
            {
                return new LocalConfig();
            }

            string json = File.ReadAllText(ConfigFilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new LocalConfig();
            }

            return JsonSerializer.Deserialize<LocalConfig>(json, JsonOptions) ?? new LocalConfig();
        }
        catch
        {
            return new LocalConfig();
        }
    }

    private void SaveInternal(LocalConfig config)
    {
        try
        {
            string? directory = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch
        {
            // Ignore local config persistence failures so the app stays operational.
        }
    }
}
