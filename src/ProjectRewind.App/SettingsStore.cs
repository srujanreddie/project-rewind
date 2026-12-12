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

        int dwellSeconds = settings.DwellDebounceSeconds is >= 1 and <= 10
            ? settings.DwellDebounceSeconds
            : 3;

        int idleTimeoutSeconds = settings.IdleTimeoutSeconds is >= 30 and <= 3600
            ? settings.IdleTimeoutSeconds
            : 180;

        string hotkey = string.IsNullOrWhiteSpace(settings.PauseHotkey)
            ? "Ctrl+Shift+P"
            : settings.PauseHotkey.Trim();

        string pinHotkey = string.IsNullOrWhiteSpace(settings.PinHotkey)
            ? "Ctrl+Shift+M"
            : settings.PinHotkey.Trim();

        int maxCapMb = Math.Clamp(settings.MaxStorageCapMb, 500, 51_200);
        int retentionDays = settings.RetentionDays <= 0
            ? 0
            : Math.Clamp(settings.RetentionDays, 1, 3650);
        RestoreLayoutPreset layoutPreset = Enum.IsDefined(settings.LayoutPreset)
            ? settings.LayoutPreset
            : RestoreLayoutPreset.SavedPositions;

        return settings with
        {
            AutoSaveIntervalSeconds = interval,
            DwellDebounceSeconds = dwellSeconds,
            IdleTimeoutSeconds = idleTimeoutSeconds,
            PauseHotkey = hotkey,
            PinHotkey = pinHotkey,
            MaxStorageCapMb = maxCapMb,
            RetentionDays = retentionDays,
            LayoutPreset = layoutPreset
        };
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
