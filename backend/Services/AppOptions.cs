using System.Text.Json;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public sealed class AppOptions
{
    private readonly object _lock = new();
    private AppSettingsDto _current;

    public string ConfigFilePath { get; }

    public bool MockMode
    {
        get { lock (_lock) return _current.MockMode; }
    }

    public AppOptions()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = AppContext.BaseDirectory;
        }

        ConfigFilePath = Path.Combine(appData, "DrawToAi", "settings.json");
        _current = BuildDefaultsFromEnvironment();

        TryLoadFromDisk();
    }

    public AppSettingsDto GetSnapshot()
    {
        lock (_lock)
        {
            return _current;
        }
    }

    public AppSettingsDto Update(AppSettingsDto incoming)
    {
        var normalized = Normalize(incoming);
        lock (_lock)
        {
            _current = normalized;
            SaveToDiskUnsafe(_current);
            return _current;
        }
    }

    public AppSettingsDto SetMockMode(bool mockMode)
    {
        lock (_lock)
        {
            _current = _current with { MockMode = mockMode };
            SaveToDiskUnsafe(_current);
            return _current;
        }
    }

    public AppSettingsDto SetDebugLogging(bool enabled)
    {
        lock (_lock)
        {
            _current = _current with { EnableDebugLogging = enabled };
            SaveToDiskUnsafe(_current);
            return _current;
        }
    }

    public AppSettingsDto SetUiLanguage(string uiLanguage)
    {
        var normalized = uiLanguage.Equals("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en";
        lock (_lock)
        {
            _current = _current with { UiLanguage = normalized };
            SaveToDiskUnsafe(_current);
            return _current;
        }
    }

    private void TryLoadFromDisk()
    {
        try
        {
            if (!File.Exists(ConfigFilePath))
            {
                SaveToDiskUnsafe(_current);
                return;
            }

            var json = File.ReadAllText(ConfigFilePath);
            var loaded = JsonSerializer.Deserialize<AppSettingsDto>(json, ProtocolJson.Options);
            if (loaded is not null)
            {
                _current = Normalize(loaded);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[AppOptions] Failed to load '{ConfigFilePath}': {ex.Message}");
        }
    }

    private void SaveToDiskUnsafe(AppSettingsDto settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, ProtocolJson.PrettyOptions);
            var tempPath = ConfigFilePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, ConfigFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[AppOptions] Failed to save '{ConfigFilePath}': {ex.Message}");
        }
    }

    private static AppSettingsDto Normalize(AppSettingsDto raw)
    {
        var asrProvider = raw.AsrProvider.Equals("gemini", StringComparison.OrdinalIgnoreCase)
            ? "gemini"
            : "whisper";

        var preset = raw.LlmProviderPreset switch
        {
            "google-ai-studio" => "google-ai-studio",
            "custom" => "custom",
            _ => "openai"
        };

        var asrLanguage = raw.AsrLanguage switch
        {
            "zh" => "zh",
            "zh-en" => "zh-en",
            "en" => "en",
            "ja" => "ja",
            _ => "auto"
        };

        var uiLanguage = string.Equals(raw.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase)
            ? "zh"
            : "en";

        return new AppSettingsDto
        {
            UiLanguage = uiLanguage,
            MockMode = raw.MockMode,
            AsrProvider = asrProvider,
            AsrLanguage = asrLanguage,
            WhisperApiUrl = FallbackIfBlank(raw.WhisperApiUrl, "https://api.openai.com/v1/audio/transcriptions"),
            WhisperApiKey = raw.WhisperApiKey.Trim(),
            WhisperModel = FallbackIfBlank(raw.WhisperModel, "whisper-1"),
            GeminiApiBaseUrl = FallbackIfBlank(raw.GeminiApiBaseUrl, "https://generativelanguage.googleapis.com/v1beta").TrimEnd('/'),
            GeminiApiKey = raw.GeminiApiKey.Trim(),
            GeminiAsrModel = FallbackIfBlank(raw.GeminiAsrModel, "gemini-3.5-flash-lite"),
            LlmProviderPreset = preset,
            LlmApiUrl = FallbackIfBlank(raw.LlmApiUrl, "https://api.openai.com/v1/chat/completions"),
            LlmApiKey = raw.LlmApiKey.Trim(),
            LlmModel = FallbackIfBlank(raw.LlmModel, "gpt-4o-mini"),
            SendCanvasImage = raw.SendCanvasImage,
            EnableTwoStageIr = raw.EnableTwoStageIr,
            EnableDebugLogging = raw.EnableDebugLogging
        };
    }

    private static AppSettingsDto BuildDefaultsFromEnvironment()
    {
        var openAiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? string.Empty;
        var geminiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty;

        var whisperUrl = GetEnvOrDefault("WHISPER_API_URL", "https://api.openai.com/v1/audio/transcriptions");
        var whisperKey = GetEnvOrDefault("WHISPER_API_KEY", openAiKey);
        var whisperModel = GetEnvOrDefault("WHISPER_MODEL", "whisper-1");

        var llmUrl = GetEnvOrDefault("LLM_API_URL", "https://api.openai.com/v1/chat/completions");
        var llmKey = GetEnvOrDefault("LLM_API_KEY", openAiKey);
        var llmModel = GetEnvOrDefault("LLM_MODEL", "gpt-4o-mini");

        var useGeminiDefault = string.IsNullOrWhiteSpace(openAiKey) && !string.IsNullOrWhiteSpace(geminiKey);
        if (useGeminiDefault)
        {
            llmUrl = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
            llmKey = geminiKey;
            llmModel = "gemini-3.5-flash-lite";
        }

        var asrProvider = useGeminiDefault ? "gemini" : "whisper";
        var preset = llmUrl.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase)
            ? "google-ai-studio"
            : llmUrl.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase)
                ? "openai"
                : "custom";

        bool mockMode;
        var mockEnv = Environment.GetEnvironmentVariable("MOCK_MODE");
        if (!string.IsNullOrWhiteSpace(mockEnv))
        {
            mockMode = mockEnv.Equals("true", StringComparison.OrdinalIgnoreCase) || mockEnv == "1";
        }
        else
        {
            var hasAsrKey = asrProvider == "gemini"
                ? !string.IsNullOrWhiteSpace(geminiKey)
                : !string.IsNullOrWhiteSpace(whisperKey);
            mockMode = !hasAsrKey || string.IsNullOrWhiteSpace(llmKey);
        }

        var uiLangEnv = GetEnvOrDefault("UI_LANGUAGE", "en");
        var uiLanguage = uiLangEnv.Equals("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en";

        return new AppSettingsDto
        {
            UiLanguage = uiLanguage,
            MockMode = mockMode,
            AsrProvider = asrProvider,
            AsrLanguage = "auto",
            WhisperApiUrl = whisperUrl,
            WhisperApiKey = whisperKey.Trim(),
            WhisperModel = whisperModel,
            GeminiApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            GeminiApiKey = geminiKey.Trim(),
            GeminiAsrModel = "gemini-3.5-flash-lite",
            LlmProviderPreset = preset,
            LlmApiUrl = llmUrl,
            LlmApiKey = llmKey.Trim(),
            LlmModel = llmModel,
            SendCanvasImage = true,
            EnableTwoStageIr = false,
            EnableDebugLogging = true
        };
    }

    private static string GetEnvOrDefault(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static string FallbackIfBlank(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
