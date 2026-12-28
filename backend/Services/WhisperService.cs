using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public sealed class WhisperService
{
    private readonly HttpClient _httpClient;
    private readonly AppOptions _options;
    private readonly DebugTraceService _trace;

    public WhisperService(HttpClient httpClient, AppOptions options, DebugTraceService trace)
    {
        _httpClient = httpClient;
        _options = options;
        _trace = trace;
    }

    public async Task<(string Text, bool IsMock)> TranscribeAsync(
        byte[] wavBytes,
        TopologyDto topology,
        DeltaDto delta,
        string mode = "arch",
        CancellationToken cancellationToken = default)
    {
        var settings = _options.GetSnapshot();

        var isZh = string.Equals(settings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);

        if (settings.MockMode)
        {
            var sw = Stopwatch.StartNew();
            await Task.Delay(180, cancellationToken).ConfigureAwait(false);
            var text = mode == "live"
                ? (isZh
                    ? $"[Mock ASR | {wavBytes.Length} B] 把画布涂鸦做成一个可立即游玩的手绘风格小游戏，加上 Web Audio 复古音效、粒子特效和屏幕震动！"
                    : $"[Mock ASR | {wavBytes.Length} B] Turn this canvas doodle into an immediately playable hand-drawn mini-game with retro Web Audio SFX, particles, and screen shake!")
                : BuildMockTranscript(wavBytes.Length, topology, delta, isZh);
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "ASR",
                Provider = "Mock",
                Model = "mock-asr",
                Endpoint = "local://mock",
                DurationMs = sw.ElapsedMilliseconds,
                RequestPayload = $"mode={mode}, wavBytes={wavBytes.Length}",
                ResponsePayload = text
            });
            return (text, true);
        }

        // Space press/release still commits even if no usable audio frames (> 44-byte WAV header) were captured,
        // or if the captured buffer is pure silence/static noise (avoids ASR hallucinations on unplugged mics).
        var (isSilent, peak, rms) = AnalyzeWavSignal(wavBytes);
        if (wavBytes.Length <= 44 || isSilent)
        {
            var fallback = mode == "live"
                ? (isZh
                    ? "（用户未说话，请严格按照画面上的涂鸦草图、红笔圈注与手写文字意图直接生成或修改作品。）"
                    : "(No speech captured; strictly follow the canvas doodles, red-pen circles/annotations, and handwritten instructions to build or update the prototype.)")
                : BuildCanvasOnlyFallbackPrompt(topology, delta, isZh);
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "ASR",
                Provider = wavBytes.Length <= 44 ? "Fallback (No Audio)" : "Fallback (Silence Gate)",
                Model = "none",
                Endpoint = "local://canvas-only",
                DurationMs = 0,
                RequestPayload = $"mode={mode}, wavBytes={wavBytes.Length}, peak={peak}, rms={rms:F1} (skipped ASR API)",
                ResponsePayload = fallback
            });
            return (fallback, false);
        }

        if (settings.AsrProvider.Equals("gemini", StringComparison.OrdinalIgnoreCase))
        {
            return (await TranscribeWithGeminiAsync(wavBytes, settings, cancellationToken).ConfigureAwait(false), false);
        }

        return (await TranscribeWithWhisperAsync(wavBytes, settings, cancellationToken).ConfigureAwait(false), false);
    }

    private async Task<string> TranscribeWithWhisperAsync(
        byte[] wavBytes,
        AppSettingsDto settings,
        CancellationToken cancellationToken)
    {
        var isZh = string.Equals(settings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(settings.WhisperApiKey))
        {
            throw new InvalidOperationException(isZh
                ? "Whisper API Key 未配置。请在设置面板填写 Key 或开启 Mock Mode。"
                : "Whisper API Key is not configured. Set the key in Settings or enable Mock Mode.");
        }

        using var form = new MultipartFormDataContent();
        var audioContent = new ByteArrayContent(wavBytes);
        audioContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audioContent, "file", "audio.wav");
        form.Add(new StringContent(settings.WhisperModel), "model");

        var whisperLang = ResolveWhisperLanguage(settings.AsrLanguage);
        if (!string.IsNullOrEmpty(whisperLang))
        {
            form.Add(new StringContent(whisperLang), "language");
        }

        if (settings.AsrLanguage == "zh-en")
        {
            form.Add(new StringContent("请使用简体中文输出，保留英文技术术语如 Service、Redis、API、SQL。"), "prompt");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.WhisperApiUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.WhisperApiKey);
        request.Content = form;

        var sw = Stopwatch.StartNew();
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        sw.Stop();

        if (!response.IsSuccessStatusCode)
        {
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "ASR",
                Provider = "Whisper",
                Model = settings.WhisperModel,
                Endpoint = settings.WhisperApiUrl,
                DurationMs = sw.ElapsedMilliseconds,
                RequestPayload = $"multipart/form-data model={settings.WhisperModel}, audio.wav={wavBytes.Length} B",
                ResponsePayload = body,
                Error = $"HTTP {(int)response.StatusCode}"
            });
            throw new HttpRequestException(
                $"Whisper API returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}");
        }

        var resultText = body.Trim();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("text", out var textProp))
            {
                resultText = textProp.GetString()?.Trim() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            // Fallback for endpoints returning plain text
        }

        _trace.Record(new DebugTraceEntryDto
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Stage = "ASR",
            Provider = "Whisper",
            Model = settings.WhisperModel,
            Endpoint = settings.WhisperApiUrl,
            DurationMs = sw.ElapsedMilliseconds,
            RequestPayload = $"multipart/form-data model={settings.WhisperModel}, audio.wav={wavBytes.Length} B",
            ResponsePayload = body
        });

        return resultText;
    }

    private async Task<string> TranscribeWithGeminiAsync(
        byte[] wavBytes,
        AppSettingsDto settings,
        CancellationToken cancellationToken)
    {
        var apiKey = !string.IsNullOrWhiteSpace(settings.GeminiApiKey)
            ? settings.GeminiApiKey
            : (settings.LlmProviderPreset == "google-ai-studio" ? settings.LlmApiKey : string.Empty);

        var isZh = string.Equals(settings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(isZh
                ? "Google AI Studio (Gemini) API Key 未配置。请在设置面板填写 Key 或开启 Mock Mode。"
                : "Google AI Studio (Gemini) API Key is not configured. Set the key in Settings or enable Mock Mode.");
        }

        var endpoint = $"{settings.GeminiApiBaseUrl.TrimEnd('/')}/models/{settings.GeminiAsrModel}:generateContent";
        var transcriptionPrompt = BuildGeminiTranscriptionPrompt(settings.AsrLanguage);
        var payload = new
        {
            contents = new[]
            {
                new
                {
                    parts = new object[]
                    {
                        new { text = transcriptionPrompt },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = "audio/wav",
                                data = Convert.ToBase64String(wavBytes)
                            }
                        }
                    }
                }
            }
        };

        var requestJson = JsonSerializer.Serialize(payload);
        var sw = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Add("x-goog-api-key", apiKey);
        request.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        sw.Stop();

        if (!response.IsSuccessStatusCode)
        {
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "ASR",
                Provider = "Google AI Studio (Gemini)",
                Model = settings.GeminiAsrModel,
                Endpoint = endpoint,
                DurationMs = sw.ElapsedMilliseconds,
                RequestPayload = requestJson,
                ResponsePayload = body,
                Error = $"HTTP {(int)response.StatusCode}"
            });
            throw new HttpRequestException(
                $"Gemini ASR returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        var usage = DebugTraceService.ParseGeminiUsage(doc.RootElement);
        _trace.Record(new DebugTraceEntryDto
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Stage = "ASR",
            Provider = "Google AI Studio (Gemini)",
            Model = settings.GeminiAsrModel,
            Endpoint = endpoint,
            DurationMs = sw.ElapsedMilliseconds,
            Usage = usage,
            RequestPayload = requestJson,
            ResponsePayload = body
        });
        if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
            candidates.ValueKind == JsonValueKind.Array &&
            candidates.GetArrayLength() > 0 &&
            candidates[0].TryGetProperty("content", out var content) &&
            content.TryGetProperty("parts", out var parts) &&
            parts.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                {
                    sb.Append(textEl.GetString());
                }
            }

            var result = sb.ToString().Trim();
            if (!string.IsNullOrEmpty(result))
            {
                return result;
            }
        }

        throw new InvalidOperationException($"Gemini ASR returned no transcript text: {body}");
    }

    private static string? ResolveWhisperLanguage(string asrLanguage) => asrLanguage switch
    {
        "zh" or "zh-en" => "zh",
        "en" => "en",
        "ja" => "ja",
        _ => null
    };

    private static string BuildGeminiTranscriptionPrompt(string asrLanguage) => asrLanguage switch
    {
        "zh" => "Transcribe the spoken audio verbatim into Simplified Chinese (简体中文). Output only the transcript text with no extra explanation.",
        "zh-en" => "Transcribe the spoken audio verbatim into Simplified Chinese (简体中文), preserving English technical terms (such as Service, Redis, API, DB, SQL) in English. Output only the transcript text with no extra explanation.",
        "en" => "Transcribe the spoken audio verbatim in English. Output only the transcript text with no extra explanation.",
        "ja" => "Transcribe the spoken audio verbatim in Japanese. Output only the transcript text with no extra explanation.",
        _ => "Transcribe the spoken audio verbatim in its original language. Output only the transcript text with no extra explanation."
    };

    private static (bool IsSilent, int Peak, double Rms) AnalyzeWavSignal(byte[] wavBytes)
    {
        if (wavBytes.Length <= 44)
        {
            return (true, 0, 0);
        }

        // Locate "data" chunk if present, else default to offset 44
        int dataOffset = 44;
        int offset = 12;
        while (offset + 8 <= wavBytes.Length)
        {
            if (wavBytes[offset] == (byte)'d' &&
                wavBytes[offset + 1] == (byte)'a' &&
                wavBytes[offset + 2] == (byte)'t' &&
                wavBytes[offset + 3] == (byte)'a')
            {
                dataOffset = offset + 8;
                break;
            }
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.AsSpan(offset + 4, 4));
            if (chunkSize == 0 || chunkSize > (uint)wavBytes.Length)
            {
                break;
            }
            offset += 8 + (int)chunkSize + ((int)chunkSize % 2);
        }

        int sampleCount = (wavBytes.Length - dataOffset) / 2;
        if (sampleCount <= 0)
        {
            return (true, 0, 0);
        }

        int peak = 0;
        double sumSquares = 0;
        for (int i = dataOffset; i + 1 < wavBytes.Length; i += 2)
        {
            short sample = BinaryPrimitives.ReadInt16LittleEndian(wavBytes.AsSpan(i, 2));
            int abs = sample == short.MinValue ? 32768 : Math.Abs((int)sample);
            if (abs > peak) peak = abs;
            sumSquares += (double)sample * sample;
        }

        double rms = Math.Sqrt(sumSquares / sampleCount);
        bool isSilent = peak < 350 && rms < 60;
        return (isSilent, peak, rms);
    }

    private static string BuildCanvasOnlyFallbackPrompt(TopologyDto topology, DeltaDto delta, bool isZh)
    {
        if (delta.RedPenFocusedIds.Count > 0)
        {
            return isZh
                ? "（用户未说话，仅提交画布）请直接阅读红笔圈选区域或画布上的手绘/手写内容，按用户意图响应。"
                : "(No speech captured; canvas only) Read the red-pen focus area and hand-drawn/handwritten content on the canvas and respond directly to the user's intent.";
        }

        if (delta.CreatedIds.Count > 0 || delta.ModifiedIds.Count > 0)
        {
            return isZh
                ? $"（用户未说话，仅提交画布）请结合本次新增({delta.CreatedIds.Count})/修改({delta.ModifiedIds.Count})内容与画布上已有元素响应用户意图。"
                : $"(No speech captured; canvas only) Respond to the user's intent based on the {delta.CreatedIds.Count} created / {delta.ModifiedIds.Count} modified elements and existing canvas content.";
        }

        return isZh
            ? $"（用户未说话，仅提交画布）请直接查看当前画布（{topology.Nodes.Count} 框节点，{topology.Edges.Count} 连线）及手绘/手写内容，按用户意图响应。"
            : $"(No speech captured; canvas only) Inspect the current canvas ({topology.Nodes.Count} box nodes, {topology.Edges.Count} edges) and any hand-drawn/handwritten content, and respond directly.";
    }

    private static string BuildMockTranscript(int wavByteCount, TopologyDto topology, DeltaDto delta, bool isZh)
    {
        var focusedNames = delta.RedPenFocusedIds
            .Select(id => topology.Nodes.FirstOrDefault(n => n.Id == id))
            .Where(n => n is not null)
            .Select(n => string.IsNullOrWhiteSpace(n!.Label) ? $"{n.Kind}({n.Id[^6..]})" : n.Label)
            .ToList();

        if (focusedNames.Count > 0)
        {
            return isZh
                ? $"[Mock ASR | {wavByteCount} B] 帮我检查红笔圈出的节点 {string.Join("、", focusedNames)}，优化它们的职责命名并分析上下游同步/异步链路瓶颈。"
                : $"[Mock ASR | {wavByteCount} B] Inspect the red-pen focused nodes ({string.Join(", ", focusedNames)}), refine their labels/responsibilities, and analyze upstream/downstream sync & async bottlenecks.";
        }

        if (delta.CreatedIds.Count > 0)
        {
            return isZh
                ? $"[Mock ASR | {wavByteCount} B] 我刚新增了 {delta.CreatedIds.Count} 个元素，请结合当前 {topology.Nodes.Count} 个节点和 {topology.Edges.Count} 条连线给出架构建议并帮我补全节点命名。"
                : $"[Mock ASR | {wavByteCount} B] I just added {delta.CreatedIds.Count} elements. Review the current {topology.Nodes.Count} nodes and {topology.Edges.Count} edges and suggest clearer node labels.";
        }

        return isZh
            ? $"[Mock ASR | {wavByteCount} B] 请分析当前架构拓扑（共 {topology.Nodes.Count} 个节点、{topology.Edges.Count} 条连线），指出单点风险并给出改进建议。"
            : $"[Mock ASR | {wavByteCount} B] Analyze the current architecture topology ({topology.Nodes.Count} nodes, {topology.Edges.Count} edges), identify single points of failure, and suggest improvements.";
    }
}
