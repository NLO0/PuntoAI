using System.Text.Json;
using PuntoAI.Core.Ai;

namespace PuntoAI.Core.Settings;

public enum NoSelectionMode
{
    /// <summary>Если ничего не выделено — ничего не делать.</summary>
    Off,
    /// <summary>Если ничего не выделено — взять текст от начала строки до курсора (Shift+Home).</summary>
    SelectLine
}

public sealed class AppSettings
{
    // --- Раскладка ---
    public bool EnableLayoutSwitcher { get; set; } = true;
    public bool AutoSwitchOnSpace { get; set; } = true;
    public string HotkeyConvertLastWord { get; set; } = "Pause";
    public string HotkeyConvertSelection { get; set; } = "Shift+Pause";
    public string[] IgnoredWords { get; set; } =
    [
        "http", "https", "html", "css", "sql", "cmd", "ctrl", "npm", "ssh", "git", "pdf", "php", "xml",
        "json", "www", "com", "ftp", "dll", "exe", "api", "gpt", "lan", "wan", "dns", "vpn",
    ];
    public string[] ExcludedProcesses { get; set; } = ["keepass", "keepassxc", "bitwarden", "1password"];

    // --- AI-коррекция ---
    public string HotkeyAiCorrection { get; set; } = "Ctrl+Alt+G";
    public bool AutoCheckSentences { get; set; }
    public int AutoCheckIdleMs { get; set; } = 1500;
    public string Provider { get; set; } = ProviderPresets.Default.Name;
    public string BaseUrl { get; set; } = ProviderPresets.Default.BaseUrl;
    public string Model { get; set; } = ProviderPresets.Default.Model;
    public string[] FallbackModels { get; set; } = [];
    /// <summary>Ключ, зашифрованный DPAPI (base64). Открытым текстом на диск не пишется.</summary>
    public string ApiKeyProtected { get; set; } = "";
    public double Temperature { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public string ProxyUrl { get; set; } = "";
    public CorrectionMode Mode { get; set; } = CorrectionMode.WithGrammar;
    public string ExtraInstructions { get; set; } = "";
    public NoSelectionMode NoSelection { get; set; } = NoSelectionMode.SelectLine;
    public int MaxChars { get; set; } = 4000;
    public bool ShowNoChangesToast { get; set; } = true;

    // --- Система ---
    public bool StartWithWindows { get; set; }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this)) ?? new AppSettings();
}
