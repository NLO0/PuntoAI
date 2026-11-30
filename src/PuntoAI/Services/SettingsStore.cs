using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PuntoAI.Core.Ai;
using PuntoAI.Core.Settings;

namespace PuntoAI.Services;

internal static class SettingsStore
{
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PuntoAI");

    public static string FilePath => Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(out bool existed)
    {
        existed = File.Exists(FilePath);
        if (!existed) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Error("settings-load", ex);
            try { File.Copy(FilePath, FilePath + ".broken", overwrite: true); } catch { /* ignore */ }
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Json));
    }

    // --- API-ключ: хранится только в зашифрованном виде (DPAPI, привязка к учётной записи Windows) ---

    public static string GetApiKey(AppSettings s)
    {
        if (string.IsNullOrEmpty(s.ApiKeyProtected)) return "";
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(s.ApiKeyProtected), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex)
        {
            Log.Error("apikey-decrypt", ex);
            return "";
        }
    }

    public static void SetApiKey(AppSettings s, string key)
    {
        s.ApiKeyProtected = string.IsNullOrWhiteSpace(key)
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
    }

    public static LlmOptions ToLlmOptions(AppSettings s) => new()
    {
        BaseUrl = s.BaseUrl,
        ApiKey = GetApiKey(s),
        Model = s.Model,
        FallbackModels = s.FallbackModels,
        Temperature = s.Temperature,
        TimeoutSeconds = s.TimeoutSeconds,
        ProxyUrl = s.ProxyUrl,
        Mode = s.Mode,
        ExtraInstructions = s.ExtraInstructions,
        RaceModels = s.RaceModels,
        DisableReasoning = s.DisableReasoning,
    };
}
