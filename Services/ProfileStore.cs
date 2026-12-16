using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using WoWWirelessStudio.Models;

namespace WoWWirelessStudio.Services;

public static class ProfileStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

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
            var defaults = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                JsonSerializer.Serialize(MouseSettings.Default, Options), Options);
            if (stored == null || defaults == null)
            {
                return MouseSettings.Default;
            }

            int storedSchema = 1;
            if (stored.TryGetValue("schemaVersion", out var schemaElement) &&
                schemaElement.TryGetInt32(out int parsedSchema))
            {
                storedSchema = parsedSchema;
            }

            // Forward-compatible: fields added in later versions fall back to defaults
            // instead of silently becoming 0 / false.
            foreach (var pair in stored)
            {
                defaults[pair.Key] = pair.Value;
            }

            var hadLanguage = stored.ContainsKey("language");
            var loaded = JsonSerializer.Deserialize<MouseSettings>(
                JsonSerializer.Serialize(defaults, Options), Options) ?? MouseSettings.Default;

            var settings = Migrate(loaded, storedSchema);
            if (!hadLanguage)
            {
                settings = settings with
                {
                    Language = Localization.Normalize(CultureInfo.CurrentUICulture.Name)
                };
            }

            if (settings != loaded)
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

    private static MouseSettings Migrate(MouseSettings settings, int storedSchema)
    {
        if (storedSchema >= 2)
        {
            return settings;
        }

        // Schema 1 shipped with placeholder 1620 / 3240 defaults. The retail
        // SteelSeries profile (and the printed manual) uses 1600 / 3200.
        var cpi1 = settings.Cpi1 == 1620 ? 1600u : settings.Cpi1;
        var cpi2 = settings.Cpi2 == 3240 ? 3200u : settings.Cpi2;

        return settings with
        {
            Cpi1 = cpi1,
            Cpi2 = cpi2,
            SchemaVersion = 2
        };
    }

    public static void Save(MouseSettings settings)
    {
        File.WriteAllText(GetPath(), JsonSerializer.Serialize(settings, Options));
    }

    private static string GetPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WoWWirelessStudio",
        "settings.json");
}
