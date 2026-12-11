using System.Text.Json;

namespace ProjectRewind.App;

internal sealed class SettingsStore
{
    internal static readonly int[] SupportedIntervalSeconds = [10, 20, 30, 60, 300];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _settingsPath;

    public SettingsStore()
        : this(GetDefaultSettingsPath())
    {
    }

    internal SettingsStore(string settingsPath)
    {
        _settingsPath = settingsPath;
    }

    internal string SettingsPath => _settingsPath;

    internal static string GetDefaultSettingsPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectRewind",
            "settings.json");

    internal static AppSettings Normalize(AppSettings? settings)
    {
        if (settings is null)
        {
            return new AppSettings();
        }

        int interval = SupportedIntervalSeconds.Contains(settings.AutoSaveIntervalSeconds)
            ? settings.AutoSaveIntervalSeconds
            : 10;

        return settings with { AutoSaveIntervalSeconds = interval };
    }

    internal AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
        {
            return new AppSettings();
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(_settingsPath);
            if (bytes.Length == 0)
            {
                return new AppSettings();
            }

            AppSettings? decoded = JsonSerializer.Deserialize<AppSettings>(bytes, JsonOptions);
            return Normalize(decoded);
        }
        catch
        {
            return new AppSettings();
        }
    }

    internal void Save(AppSettings settings)
    {
        AppSettings normalized = Normalize(settings);
        string dir = Path.GetDirectoryName(_settingsPath)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectRewind");
        Directory.CreateDirectory(dir);

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(normalized, JsonOptions);
        string tmpPath = Path.Combine(dir, $"{Path.GetFileName(_settingsPath)}.{Environment.ProcessId}.tmp");

        try
        {
            using (var fs = new FileStream(
                tmpPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.WriteThrough))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(_settingsPath))
            {
                File.Replace(tmpPath, _settingsPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmpPath, _settingsPath, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }
}
