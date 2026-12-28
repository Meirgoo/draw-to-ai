using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public sealed partial class ModelDiscoveryService
{
    private readonly HttpClient _httpClient;

    public ModelDiscoveryService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<(IReadOnlyList<DiscoveredModelDto> Models, string? RecommendedOldest)> ListModelsAsync(
        string target,
        string apiUrl,
        string apiKey,
        string? preset,
        string uiLanguage = "en",
        CancellationToken cancellationToken = default)
    {
        var isZh = string.Equals(uiLanguage, "zh", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(isZh
                ? "请先填写 API Key 再获取可用模型列表。"
                : "Please enter an API Key before fetching available models.");
        }

        var isGeminiNative =
            target.Equals("gemini_asr", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preset, "google-ai-studio", StringComparison.OrdinalIgnoreCase) ||
            apiUrl.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase);

        if (isGeminiNative)
        {
            var baseUrl = ExtractGeminiBaseUrl(apiUrl);
            var models = await FetchGeminiModelsAsync(baseUrl, apiKey.Trim(), isZh, cancellationToken).ConfigureAwait(false);
            var sorted = SortOldestFirst(models, preferGeminiFamily: true);
            return (sorted, sorted.FirstOrDefault()?.Id);
        }

        var openAiModelsUrl = DeriveOpenAiModelsUrl(apiUrl);
        var openAiModels = await FetchOpenAiModelsAsync(openAiModelsUrl, apiKey.Trim(), isZh, cancellationToken).ConfigureAwait(false);
        var sortedOpenAi = SortOldestFirst(openAiModels, preferGeminiFamily: false);
        return (sortedOpenAi, sortedOpenAi.FirstOrDefault()?.Id);
    }

    private async Task<List<ModelCandidate>> FetchGeminiModelsAsync(
        string baseUrl,
        string apiKey,
        bool isZh,
        CancellationToken cancellationToken)
    {
        var result = new List<ModelCandidate>();
        string? pageToken = null;

        do
        {
            var url = string.IsNullOrEmpty(pageToken)
                ? $"{baseUrl}/models?pageSize=100"
                : $"{baseUrl}/models?pageSize=100&pageToken={Uri.EscapeDataString(pageToken)}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("x-goog-api-key", apiKey);

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(isZh
                    ? $"获取 Gemini 模型列表失败 ({(int)response.StatusCode}): {body}"
                    : $"Failed to fetch Gemini models ({(int)response.StatusCode}): {body}");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out var modelsEl) &&
                modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsEl.EnumerateArray())
                {
                    if (!SupportsGenerateContent(item))
                    {
                        continue;
                    }

                    var rawName = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(rawName))
                    {
                        continue;
                    }

                    var id = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? rawName["models/".Length..]
                        : rawName;

                    if (IsNonChatGeminiModel(id))
                    {
                        continue;
                    }

                    var displayName = item.TryGetProperty("displayName", out var dispEl) &&
                                      !string.IsNullOrWhiteSpace(dispEl.GetString())
                        ? dispEl.GetString()!
                        : id;

                    var version = item.TryGetProperty("version", out var verEl) ? verEl.GetString() : null;
                    result.Add(new ModelCandidate(id, displayName, version, Created: null));
                }
            }

            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var nextEl)
                ? nextEl.GetString()
                : null;
        }
        while (!string.IsNullOrEmpty(pageToken));

        return result;
    }

    private async Task<List<ModelCandidate>> FetchOpenAiModelsAsync(
        string modelsUrl,
        string apiKey,
        bool isZh,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, modelsUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(isZh
                ? $"获取模型列表失败 ({(int)response.StatusCode}): {body}"
                : $"Failed to fetch models ({(int)response.StatusCode}): {body}");
        }

        var result = new List<ModelCandidate>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("data", out var dataEl) &&
            dataEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dataEl.EnumerateArray())
            {
                var rawId = item.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    continue;
                }

                var id = rawId.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                    ? rawId["models/".Length..]
                    : rawId;

                if (IsNonChatOpenAiModel(id))
                {
                    continue;
                }

                long? created = item.TryGetProperty("created", out var createdEl) &&
                                createdEl.ValueKind == JsonValueKind.Number &&
                                createdEl.TryGetInt64(out var ts)
                    ? ts
                    : null;

                result.Add(new ModelCandidate(id, id, Version: null, Created: created));
            }
        }

        return result;
    }

    private static bool SupportsGenerateContent(JsonElement modelEl)
    {
        if (!modelEl.TryGetProperty("supportedGenerationMethods", out var methodsEl) ||
            methodsEl.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        foreach (var m in methodsEl.EnumerateArray())
        {
            if (string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNonChatGeminiModel(string id)
    {
        return id.Contains("embedding", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("imagen", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("veo", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("lyria", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("aqa", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("tts", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("image", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNonChatOpenAiModel(string id)
    {
        return id.Contains("embedding", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("whisper", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("tts", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("dall-e", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("moderation", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("sora", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("realtime", StringComparison.OrdinalIgnoreCase) ||
               id.Contains("transcribe", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractGeminiBaseUrl(string apiUrl)
    {
        const string defaultBase = "https://generativelanguage.googleapis.com/v1beta";
        if (string.IsNullOrWhiteSpace(apiUrl))
        {
            return defaultBase;
        }

        var trimmed = apiUrl.Trim().TrimEnd('/');
        var openaiIdx = trimmed.IndexOf("/openai", StringComparison.OrdinalIgnoreCase);
        if (openaiIdx > 0)
        {
            return trimmed[..openaiIdx];
        }

        return trimmed.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : defaultBase;
    }

    private static string DeriveOpenAiModelsUrl(string chatCompletionsUrl)
    {
        if (string.IsNullOrWhiteSpace(chatCompletionsUrl))
        {
            return "https://api.openai.com/v1/models";
        }

        var trimmed = chatCompletionsUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[..^"/chat/completions".Length] + "/models";
        }

        if (trimmed.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return trimmed + "/models";
    }

    private static List<DiscoveredModelDto> SortOldestFirst(
        IEnumerable<ModelCandidate> candidates,
        bool preferGeminiFamily)
    {
        return candidates
            .DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => preferGeminiFamily && !c.Id.StartsWith("gemini", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(c => ParseVersionTuple(c.Id).Major)
            .ThenBy(c => ParseVersionTuple(c.Id).Minor)
            .ThenBy(c => ParseVersionTuple(c.Id).Patch)
            .ThenBy(c => GetTierWeight(c.Id))
            .ThenBy(c => c.Created ?? long.MaxValue)
            .ThenBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .Select(c => new DiscoveredModelDto(c.Id, c.DisplayName, c.Version))
            .ToList();
    }

    private static (int Major, int Minor, int Patch) ParseVersionTuple(string id)
    {
        var match = VersionRegex().Match(id);
        if (!match.Success)
        {
            return (int.MaxValue, int.MaxValue, int.MaxValue);
        }

        int major = int.TryParse(match.Groups[1].Value, out var m1) ? m1 : int.MaxValue;
        int minor = match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out var m2) ? m2 : 0;
        int patch = match.Groups[3].Success && int.TryParse(match.Groups[3].Value, out var m3) ? m3 : 0;
        return (major, minor, patch);
    }

    private static int GetTierWeight(string id)
    {
        // Prefer lighter/older baseline variants first within the same version (e.g. flash-lite < flash < pro)
        if (id.Contains("lite", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("nano", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (id.Contains("mini", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("flash", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (id.Contains("pro", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("ultra", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        return 2;
    }

    [GeneratedRegex(@"(?:^|[-/])(\d+)(?:\.(\d+))?(?:\.(\d+))?", RegexOptions.Compiled)]
    private static partial Regex VersionRegex();

    private sealed record ModelCandidate(string Id, string DisplayName, string? Version, long? Created);
}
