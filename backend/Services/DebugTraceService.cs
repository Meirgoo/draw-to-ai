using System.Text.Json;
using System.Text.RegularExpressions;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public sealed partial class DebugTraceService
{
    private readonly AppOptions _options;
    private readonly object _fileLock = new();
    private Action<DebugTraceEntryDto>? _sink;

    public string LogDirectory { get; }

    public DebugTraceService(AppOptions options)
    {
        _options = options;
        var configDir = Path.GetDirectoryName(options.ConfigFilePath) ?? AppContext.BaseDirectory;
        LogDirectory = Path.Combine(configDir, "logs");
    }

    public void AttachUiSink(Action<DebugTraceEntryDto> sink)
    {
        _sink = sink;
    }

    public void Record(DebugTraceEntryDto entry)
    {
        if (!_options.GetSnapshot().EnableDebugLogging)
        {
            return;
        }

        var sanitized = entry with
        {
            RequestPayload = SanitizeBase64Blobs(entry.RequestPayload),
            ResponsePayload = SanitizeBase64Blobs(entry.ResponsePayload)
        };

        WriteToDisk(sanitized);
        _sink?.Invoke(sanitized);
    }

    public static (int ImageCount, int ImageBytes) MeasureImages(CanvasImagesDto? images)
    {
        int count = 0;
        int bytes = 0;

        if (!string.IsNullOrWhiteSpace(images?.FullImageDataUrl))
        {
            count++;
            bytes += EstimateDataUrlBytes(images.FullImageDataUrl);
        }

        if (!string.IsNullOrWhiteSpace(images?.FocusCropDataUrl))
        {
            count++;
            bytes += EstimateDataUrlBytes(images.FocusCropDataUrl);
        }

        return (count, bytes);
    }

    public static TokenUsageDto? ParseOpenAiUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usageEl) ||
            usageEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int prompt = usageEl.TryGetProperty("prompt_tokens", out var pEl) && pEl.TryGetInt32(out var p) ? p : 0;
        int completion = usageEl.TryGetProperty("completion_tokens", out var cEl) && cEl.TryGetInt32(out var c) ? c : 0;
        int total = usageEl.TryGetProperty("total_tokens", out var tEl) && tEl.TryGetInt32(out var t) ? t : (prompt + completion);
        return new TokenUsageDto(prompt, completion, total);
    }

    public static TokenUsageDto? ParseGeminiUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usageEl) ||
            usageEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int prompt = usageEl.TryGetProperty("promptTokenCount", out var pEl) && pEl.TryGetInt32(out var p) ? p : 0;
        int completion = usageEl.TryGetProperty("candidatesTokenCount", out var cEl) && cEl.TryGetInt32(out var c) ? c : 0;
        int total = usageEl.TryGetProperty("totalTokenCount", out var tEl) && tEl.TryGetInt32(out var t) ? t : (prompt + completion);
        return new TokenUsageDto(prompt, completion, total);
    }

    private void WriteToDisk(DebugTraceEntryDto entry)
    {
        try
        {
            lock (_fileLock)
            {
                Directory.CreateDirectory(LogDirectory);
                var filePath = Path.Combine(LogDirectory, $"trace-{DateTime.Now:yyyyMMdd}.jsonl");
                var line = JsonSerializer.Serialize(entry, ProtocolJson.Options);
                File.AppendAllText(filePath, line + Environment.NewLine);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DebugTraceService] Failed to write trace log: {ex.Message}");
        }
    }

    private static int EstimateDataUrlBytes(string dataUrl)
    {
        var commaIdx = dataUrl.IndexOf(',');
        var base64Len = commaIdx >= 0 ? dataUrl.Length - (commaIdx + 1) : dataUrl.Length;
        return (base64Len * 3) / 4;
    }

    private static string SanitizeBase64Blobs(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var replacedImages = DataUrlRegex().Replace(input, m =>
        {
            var header = m.Groups[1].Value;
            var payload = m.Groups[2].Value;
            var approxKb = Math.Round((payload.Length * 3.0 / 4.0) / 1024.0, 1);
            return $"\"data:{header},<omitted {payload.Length} chars (~{approxKb} KB)>\"";
        });

        return AudioDataRegex().Replace(replacedImages, m =>
        {
            var payload = m.Groups[1].Value;
            var approxKb = Math.Round((payload.Length * 3.0 / 4.0) / 1024.0, 1);
            return $"\"data\":\"<audio base64 omitted {payload.Length} chars (~{approxKb} KB)>\"";
        });
    }

    [GeneratedRegex("\"data:([^;\"]+;base64),([^\"]+)\"", RegexOptions.Compiled)]
    private static partial Regex DataUrlRegex();

    [GeneratedRegex("\"data\"\\s*:\\s*\"([^\"]{200,})\"", RegexOptions.Compiled)]
    private static partial Regex AudioDataRegex();
}
