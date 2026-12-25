using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using WoWWirelessStudio.Models;

namespace WoWWirelessStudio.Services;

public static class ProfileStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions ExportOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static MouseSettings Load()
    {
        string path = GetPath();
        if (!File.Exists(path))
        {
            return MouseSettings.Default with
            {
                Language = Localization.Normalize(CultureInfo.CurrentUICulture.Name)
            };
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                File.ReadAllText(path), Options);
            if (stored == null)
            {
                return MouseSettings.Default;
            }

            int storedSchema = ReadSchema(stored);
            bool hadLanguage = stored.ContainsKey("language");
            var settings = FromStored(stored);
            if (!hadLanguage)
            {
                settings = settings with
                {
                    Language = Localization.Normalize(CultureInfo.CurrentUICulture.Name)
                };
            }

            if (storedSchema < MouseSettings.Default.SchemaVersion || !hadLanguage)
            {
                Save(settings);
            }

            return settings;
        }
        catch
        {
            return MouseSettings.Default;
        }
    }

    public static Dictionary<string, MouseSettings> LoadProfiles(MouseSettings active)
    {
        var profiles = new Dictionary<string, MouseSettings>();
        try
        {
            string path = GetProfilesPath();
            if (File.Exists(path))
            {
                var stored = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                    File.ReadAllText(path), Options);
                if (stored != null)
                {
                    foreach (var pair in stored)
                    {
                        if (pair.Key != "Original replica" &&
                            pair.Value.ValueKind == JsonValueKind.Object)
                        {
                            profiles[pair.Key] = FromStored(ReadObject(pair.Value)) with
                            {
                                Profile = pair.Key
                            };
                        }
                    }
                }
            }
        }
        catch
        {
        }

        if (!profiles.ContainsKey("Default"))
        {
            profiles["Default"] = active.Profile == "Default" ? active : MouseSettings.Default;
        }

        if (active.Profile != "Original replica")
        {
            profiles[active.Profile] = active;
        }

        return profiles;
    }

    public static void SaveProfiles(Dictionary<string, MouseSettings> profiles)
    {
        string path = GetProfilesPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(profiles, Options));
    }

    public static void Export(
        string path,
        MouseSettings settings,
        Dictionary<string, MouseSettings> profiles)
    {
        var backup = new SettingsBackup(
            MouseSettings.Default.SchemaVersion, settings, profiles);
        File.WriteAllText(path, JsonSerializer.Serialize(backup, ExportOptions));
    }

    public static (MouseSettings Settings, Dictionary<string, MouseSettings> Profiles) Import(string path)
    {
        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            File.ReadAllText(path), Options);
        if (root == null ||
            !root.TryGetValue("settings", out var settingsElement) ||
            settingsElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException(Localization.T("Error.InvalidBackup"));
        }

        var settings = FromStored(ReadObject(settingsElement));
        var profiles = new Dictionary<string, MouseSettings>();
        if (root.TryGetValue("profiles", out var profilesElement) &&
            profilesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in profilesElement.EnumerateObject())
            {
                if (pair.Name != "Original replica" && pair.Value.ValueKind == JsonValueKind.Object)
                {
                    profiles[pair.Name] = FromStored(ReadObject(pair.Value)) with
                    {
                        Profile = pair.Name
                    };
                }
            }
        }

        if (string.IsNullOrWhiteSpace(settings.Profile))
        {
            settings = settings with { Profile = "Default" };
        }

        if (settings.Profile == "Original replica")
        {
            settings = MouseSettings.OriginalReplica with
            {
                TrayDisplay = settings.TrayDisplay,
                BatteryAlert = settings.BatteryAlert,
                ChargingToast = settings.ChargingToast,
                FullToast = settings.FullToast,
                Language = settings.Language
            };
        }

        if (!profiles.ContainsKey("Default"))
        {
            profiles["Default"] = settings.Profile == "Default" ? settings : MouseSettings.Default;
        }

        if (settings.Profile != "Original replica")
        {
            profiles[settings.Profile] = settings;
        }

        return (settings, profiles);
    }

    private static Dictionary<string, JsonElement> ReadObject(JsonElement element) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(element.GetRawText(), Options)
            ?? new Dictionary<string, JsonElement>();

    private static int ReadSchema(Dictionary<string, JsonElement> stored) =>
        stored.TryGetValue("schemaVersion", out var schemaElement) &&
        schemaElement.TryGetInt32(out int parsedSchema)
            ? parsedSchema
            : 1;

    private static MouseSettings FromStored(Dictionary<string, JsonElement> stored)
    {
        var defaults = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            JsonSerializer.Serialize(MouseSettings.Default, Options), Options)
            ?? new Dictionary<string, JsonElement>();

        // Forward-compatible: fields added in later versions fall back to defaults
        // instead of silently becoming 0 / false.
        foreach (var pair in stored)
        {
            defaults[pair.Key] = pair.Value;
        }

        var loaded = JsonSerializer.Deserialize<MouseSettings>(
            JsonSerializer.Serialize(defaults, Options), Options) ?? MouseSettings.Default;
        return Migrate(loaded, ReadSchema(stored));
    }

    internal static MouseSettings Migrate(MouseSettings settings, int storedSchema)
    {
        if (storedSchema < 2)
        {
            settings = settings with
            {
                Cpi1 = settings.Cpi1 == 1620 ? 1600u : settings.Cpi1,
                Cpi2 = settings.Cpi2 == 3240 ? 3200u : settings.Cpi2
            };
        }

        if (storedSchema < 3)
        {
            settings = settings with
            {
                LiftOffDistance = settings.LiftOffDistance is >= 1 and <= 5
                    ? settings.LiftOffDistance
                    : 3u,
                LightIntensity = settings.LightIntensity is >= 1 and <= 4
                    ? settings.LightIntensity
                    : 4u,
                LightPulsation = settings.LightPulsation is >= 1 and <= 4
                    ? settings.LightPulsation
                    : 1u,
                SchemaVersion = 3
            };
        }

        if (storedSchema < 4)
        {
            SavedMapping[]? migrated = null;
            if (settings.Mappings != null)
            {
                migrated = new SavedMapping[settings.Mappings.Length];
                for (int index = 0; index < settings.Mappings.Length; index++)
                {
                    SavedMapping mapping = settings.Mappings[index];
                    if (mapping is { TargetUsagePage: 7, TargetUsageId: >= 0x17 and <= 0x1B })
                    {
                        mapping = mapping with
                        {
                            TargetUsageId = mapping.TargetUsageId - 0x17 + 0x23
                        };
                    }

                    migrated[index] = mapping;
                }
            }

            settings = settings with { Mappings = migrated, SchemaVersion = 4 };
        }

        if (storedSchema < 5)
        {
            settings = settings with
            {
                Cpi1 = SnapCpi(settings.Cpi1),
                Cpi2 = SnapCpi(settings.Cpi2),
                SchemaVersion = 5
            };
        }

        return settings;
    }

    private static uint SnapCpi(uint value)
    {
        uint[] stages = { 1600, 2000, 2400, 3200 };
        var best = stages[0];
        foreach (var stage in stages)
        {
            var distance = stage > value ? stage - value : value - stage;
            var bestDistance = best > value ? best - value : value - best;
            if (distance < bestDistance)
            {
                best = stage;
            }
        }

        return best;
    }

    public static void Save(MouseSettings settings)
    {
        string path = GetPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
    }

    private static string GetPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WoWWirelessStudio",
        "settings.json");

    private static string GetProfilesPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WoWWirelessStudio",
        "profiles.json");
}
