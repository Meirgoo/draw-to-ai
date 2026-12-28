using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public sealed class LlmStreamingService
{
    private readonly HttpClient _httpClient;
    private readonly AppOptions _options;
    private readonly DebugTraceService _trace;

    public LlmStreamingService(HttpClient httpClient, AppOptions options, DebugTraceService trace)
    {
        _httpClient = httpClient;
        _options = options;
        _trace = trace;
    }

    public async Task<(bool Truncated, string? FinishReason)> StreamLivePrototypeAsync(
        string asrText,
        CanvasImagesDto? images,
        string? currentHtml,
        Func<string, Task> onTextChunk,
        CancellationToken cancellationToken = default)
    {
        var settings = _options.GetSnapshot();

        var isZh = string.Equals(settings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);
        if (settings.MockMode)
        {
            await StreamLiveMockAsync(asrText, currentHtml, isZh, onTextChunk, cancellationToken).ConfigureAwait(false);
            return (false, "stop");
        }

        if (string.IsNullOrWhiteSpace(settings.LlmApiKey))
        {
            throw new InvalidOperationException(isZh
                ? "LLM API Key 未配置。请在设置面板填写 Key 或开启 Mock Mode。"
                : "LLM API Key is not configured. Set the key in Settings or enable Mock Mode.");
        }

        var userPromptJson = PromptBuilder.BuildLiveUserPrompt(asrText, currentHtml);
        var hasImages = !string.IsNullOrWhiteSpace(images?.FullImageDataUrl) ||
                        !string.IsNullOrWhiteSpace(images?.FocusCropDataUrl);

        var useNativeGemini =
            string.Equals(settings.LlmProviderPreset, "google-ai-studio", StringComparison.OrdinalIgnoreCase) ||
            settings.LlmApiUrl.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase);

        if (useNativeGemini)
        {
            try
            {
                return await ExecuteGeminiNativeLiveAsync(
                    settings,
                    userPromptJson,
                    hasImages ? images : null,
                    onTextChunk,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (hasImages)
            {
                return await ExecuteGeminiNativeLiveAsync(
                    settings,
                    userPromptJson,
                    null,
                    onTextChunk,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        try
        {
            return await ExecuteOpenAiLiveAsync(
                settings,
                userPromptJson,
                hasImages ? images : null,
                maxTokens: 16384,
                onTextChunk,
                cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (hasImages)
        {
            return await ExecuteOpenAiLiveAsync(
                settings,
                userPromptJson,
                null,
                maxTokens: 16384,
                onTextChunk,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<(bool Truncated, string? FinishReason)> ExecuteGeminiNativeLiveAsync(
        AppSettingsDto settings,
        string userPromptJson,
        CanvasImagesDto? images,
        Func<string, Task> onTextChunk,
        CancellationToken cancellationToken)
    {
        var baseUrl = string.IsNullOrWhiteSpace(settings.GeminiApiBaseUrl)
            ? "https://generativelanguage.googleapis.com/v1beta"
            : settings.GeminiApiBaseUrl.TrimEnd('/');
        var endpoint = $"{baseUrl}/models/{settings.LlmModel}:generateContent";

        var userParts = new List<object>
        {
            new { text = userPromptJson }
        };

        if (!string.IsNullOrWhiteSpace(images?.FullImageDataUrl) &&
            TryParseDataUrl(images.FullImageDataUrl, out var fullMime, out var fullBase64))
        {
            userParts.Add(new
            {
                inline_data = new
                {
                    mime_type = fullMime,
                    data = fullBase64
                }
            });
        }

        if (!string.IsNullOrWhiteSpace(images?.FocusCropDataUrl) &&
            TryParseDataUrl(images.FocusCropDataUrl, out var cropMime, out var cropBase64))
        {
            userParts.Add(new { text = "Zoomed crop around the red-pen focus area:" });
            userParts.Add(new
            {
                inline_data = new
                {
                    mime_type = cropMime,
                    data = cropBase64
                }
            });
        }

        var requestBody = new
        {
            system_instruction = new
            {
                parts = new[] { new { text = PromptBuilder.LiveSystemPrompt } }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = userParts.ToArray()
                }
            },
            generationConfig = new
            {
                maxOutputTokens = 16384
            }
        };

        var requestJson = JsonSerializer.Serialize(requestBody, ProtocolJson.Options);
        var (imgCount, imgBytes) = DebugTraceService.MeasureImages(images);
        var sw = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        request.Headers.Add("x-goog-api-key", settings.LlmApiKey);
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
                Stage = "LIVE_LLM",
                Provider = "google-ai-studio (native)",
                Model = settings.LlmModel,
                Endpoint = endpoint,
                DurationMs = sw.ElapsedMilliseconds,
                ImageCount = imgCount,
                ImageBytes = imgBytes,
                RequestPayload = requestJson,
                ResponsePayload = body,
                Error = $"HTTP {(int)response.StatusCode}"
            });

            throw new HttpRequestException(
                $"Gemini Live API returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}");
        }

        var (text, usage, finishReason) = ExtractGeminiNativeChunk(body);
        var fullResponse = text ?? string.Empty;
        if (!string.IsNullOrEmpty(fullResponse))
        {
            await onTextChunk(fullResponse).ConfigureAwait(false);
        }

        var abnormalFinish =
            !string.IsNullOrEmpty(finishReason) &&
            !string.Equals(finishReason, "STOP", StringComparison.OrdinalIgnoreCase);
        var incompleteHtml = !IsCompleteLiveHtml(fullResponse);
        var isTruncated = abnormalFinish || incompleteHtml;
        var reasonLabel = finishReason ?? (incompleteHtml ? "incomplete_html" : "STOP");

        _trace.Record(new DebugTraceEntryDto
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Stage = "LIVE_LLM",
            Provider = "google-ai-studio (native)",
            Model = settings.LlmModel,
            Endpoint = endpoint,
            DurationMs = sw.ElapsedMilliseconds,
            ImageCount = imgCount,
            ImageBytes = imgBytes,
            Usage = usage,
            FinishReason = reasonLabel,
            RequestPayload = requestJson,
            ResponsePayload = string.IsNullOrEmpty(fullResponse) ? body : fullResponse,
            Error = isTruncated ? $"TRUNCATED ({reasonLabel})" : null
        });

        return (isTruncated, reasonLabel);
    }

    private static bool TryParseDataUrl(string dataUrl, out string mimeType, out string base64)
    {
        mimeType = "image/png";
        base64 = string.Empty;
        if (!dataUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int commaIdx = dataUrl.IndexOf(',');
        if (commaIdx < 0)
        {
            return false;
        }

        var header = dataUrl[5..commaIdx];
        int semiIdx = header.IndexOf(';');
        if (semiIdx > 0)
        {
            mimeType = header[..semiIdx];
        }

        base64 = dataUrl[(commaIdx + 1)..];
        return !string.IsNullOrWhiteSpace(base64);
    }

    private static (string? Token, TokenUsageDto? Usage, string? FinishReason) ExtractGeminiNativeChunk(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var usage = DebugTraceService.ParseGeminiUsage(doc.RootElement);
            string? finishReason = null;
            StringBuilder? sb = null;

            if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0)
            {
                var first = candidates[0];
                if (first.TryGetProperty("finishReason", out var frEl) &&
                    frEl.ValueKind == JsonValueKind.String)
                {
                    finishReason = frEl.GetString();
                }

                if (first.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("thought", out var thoughtEl) &&
                            thoughtEl.ValueKind == JsonValueKind.True)
                        {
                            continue;
                        }

                        if (part.TryGetProperty("text", out var textEl) &&
                            textEl.ValueKind == JsonValueKind.String)
                        {
                            sb ??= new StringBuilder();
                            sb.Append(textEl.GetString());
                        }
                    }
                }
            }

            return (sb?.ToString(), usage, finishReason);
        }
        catch (JsonException)
        {
            return (null, null, null);
        }
    }

    private async Task<(bool Truncated, string? FinishReason)> ExecuteOpenAiLiveAsync(
        AppSettingsDto settings,
        string userPromptJson,
        CanvasImagesDto? images,
        int? maxTokens,
        Func<string, Task> onTextChunk,
        CancellationToken cancellationToken)
    {
        var userContent = PromptBuilder.BuildMultimodalContent(string.Empty, userPromptJson, images);
        var messages = new object[]
        {
            new { role = "system", content = PromptBuilder.LiveSystemPrompt },
            new { role = "user", content = userContent }
        };

        object requestBody = maxTokens is not null
            ? new
            {
                model = settings.LlmModel,
                stream = false,
                max_tokens = maxTokens.Value,
                messages
            }
            : new
            {
                model = settings.LlmModel,
                stream = false,
                messages
            };

        var requestJson = JsonSerializer.Serialize(requestBody, ProtocolJson.Options);
        var (imgCount, imgBytes) = DebugTraceService.MeasureImages(images);
        var sw = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.LlmApiUrl)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.LlmApiKey);
        request.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            if (maxTokens is > 8192 && (int)response.StatusCode == 400 &&
                body.Contains("max_tokens", StringComparison.OrdinalIgnoreCase))
            {
                return await ExecuteOpenAiLiveAsync(
                    settings,
                    userPromptJson,
                    images,
                    maxTokens: 8192,
                    onTextChunk,
                    cancellationToken).ConfigureAwait(false);
            }

            sw.Stop();
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "LIVE_LLM",
                Provider = settings.LlmProviderPreset,
                Model = settings.LlmModel,
                Endpoint = settings.LlmApiUrl,
                DurationMs = sw.ElapsedMilliseconds,
                ImageCount = imgCount,
                ImageBytes = imgBytes,
                RequestPayload = requestJson,
                ResponsePayload = body,
                Error = $"HTTP {(int)response.StatusCode}"
            });

            throw new HttpRequestException(
                $"LLM API returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}");
        }

        sw.Stop();
        string fullResponse = string.Empty;
        TokenUsageDto? usage = null;
        string? finishReason = null;

        try
        {
            using var doc = JsonDocument.Parse(body);
            usage = DebugTraceService.ParseOpenAiUsage(doc.RootElement);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var msgEl) &&
                    msgEl.TryGetProperty("content", out var contentEl) &&
                    contentEl.ValueKind == JsonValueKind.String)
                {
                    fullResponse = contentEl.GetString() ?? string.Empty;
                }
                if (first.TryGetProperty("finish_reason", out var frEl) &&
                    frEl.ValueKind == JsonValueKind.String)
                {
                    finishReason = frEl.GetString();
                }
            }
        }
        catch (JsonException)
        {
            fullResponse = body;
        }

        if (!string.IsNullOrEmpty(fullResponse))
        {
            await onTextChunk(fullResponse).ConfigureAwait(false);
        }

        var hitTokenLimit =
            string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(finishReason, "MAX_TOKENS", StringComparison.OrdinalIgnoreCase);
        var incompleteHtml = !IsCompleteLiveHtml(fullResponse);
        var isTruncated = hitTokenLimit || incompleteHtml;
        var reasonLabel = finishReason ?? (incompleteHtml ? "incomplete_html" : "stop");

        _trace.Record(new DebugTraceEntryDto
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Stage = "LIVE_LLM",
            Provider = settings.LlmProviderPreset,
            Model = settings.LlmModel,
            Endpoint = settings.LlmApiUrl,
            DurationMs = sw.ElapsedMilliseconds,
            ImageCount = imgCount,
            ImageBytes = imgBytes,
            Usage = usage,
            FinishReason = reasonLabel,
            RequestPayload = requestJson,
            ResponsePayload = fullResponse,
            Error = isTruncated ? $"TRUNCATED ({reasonLabel})" : null
        });

        return (isTruncated, reasonLabel);
    }

    private static bool IsCompleteLiveHtml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        int openFence = raw.IndexOf("```html", StringComparison.OrdinalIgnoreCase);
        if (openFence >= 0)
        {
            int afterOpen = raw.IndexOf('\n', openFence);
            if (afterOpen >= 0 && raw.IndexOf("```", afterOpen + 1, StringComparison.Ordinal) > afterOpen)
            {
                return true;
            }
        }

        return raw.Contains("</html>", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task StreamLiveMockAsync(
        string asrText,
        string? currentHtml,
        bool isZh,
        Func<string, Task> onTextChunk,
        CancellationToken cancellationToken)
    {
        var accent = string.IsNullOrWhiteSpace(currentHtml) ? "#2563eb" : "#16a34a";
        var hintText = isZh
            ? "A/D or ←/→ 移动 · Space 冲刺爆发 · 点画布激活按键"
            : "A/D or ←/→ Move · Space Dash Burst · Click canvas to focus";
        var mockHtml = $$"""
            ```html
            <!DOCTYPE html>
            <html lang="{{(isZh ? "zh-CN" : "en")}}">
            <head>
              <meta charset="UTF-8" />
              <style>
                * { box-sizing: border-box; margin: 0; padding: 0; }
                html, body { width: 100%; height: 100%; overflow: hidden; background: #fffdf7; font-family: ui-monospace, monospace; user-select: none; }
                canvas { display: block; width: 100%; height: 100%; }
                #hud { position: fixed; top: 10px; left: 12px; right: 12px; display: flex; justify-content: space-between; font-size: 13px; font-weight: 700; color: #0f172a; pointer-events: none; }
                #hint { position: fixed; bottom: 10px; left: 50%; transform: translateX(-50%); font-size: 11px; color: #475569; background: rgba(255,255,255,0.85); padding: 4px 10px; border: 2px solid #0f172a; border-radius: 999px; white-space: nowrap; }
              </style>
            </head>
            <body>
              <div id="hud"><span>DOODLE DASH (MOCK)</span><span id="score">SCORE: 0</span></div>
              <canvas id="c"></canvas>
              <div id="hint">{{hintText}}</div>
              <script>
                const canvas = document.getElementById('c');
                const ctx = canvas.getContext('2d');
                const scoreEl = document.getElementById('score');
                let W = 0, H = 0, score = 0, shake = 0, audioCtx = null;
                function resize() { W = canvas.width = window.innerWidth; H = canvas.height = window.innerHeight; }
                window.addEventListener('resize', resize); resize();
                function beep(freq, dur, type = 'square') {
                  try {
                    if (!audioCtx) audioCtx = new (window.AudioContext || window.webkitAudioContext)();
                    if (audioCtx.state === 'suspended') audioCtx.resume();
                    const o = audioCtx.createOscillator(), g = audioCtx.createGain();
                    o.type = type; o.frequency.setValueAtTime(freq, audioCtx.currentTime);
                    o.frequency.exponentialRampToValueAtTime(freq * 0.5, audioCtx.currentTime + dur);
                    g.gain.setValueAtTime(0.12, audioCtx.currentTime);
                    g.gain.exponentialRampToValueAtTime(0.001, audioCtx.currentTime + dur);
                    o.connect(g); g.connect(audioCtx.destination); o.start(); o.stop(audioCtx.currentTime + dur);
                  } catch {}
                }
                const player = { x: W / 2, y: H - 56, vx: 0, r: 18 };
                const keys = {}, drops = [], parts = [];
                window.addEventListener('keydown', e => {
                  if (['Space','ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(e.code)) e.preventDefault();
                  keys[e.code] = true;
                  if (e.code === 'Space') { shake = 8; beep(520, 0.12); for (let i = 0; i < 14; i++) parts.push({ x: player.x, y: player.y, vx: (Math.random()-0.5)*9, vy: (Math.random()-0.5)*9, life: 24, c: '#dc2626' }); }
                });
                window.addEventListener('keyup', e => { keys[e.code] = false; });
                setInterval(() => { drops.push({ x: 30 + Math.random() * Math.max(40, W - 60), y: -20, vy: 2.2 + Math.random() * 2.4, r: 13 }); }, 550);
                function loop() {
                  requestAnimationFrame(loop);
                  if (keys['ArrowLeft'] || keys['KeyA']) player.vx -= 0.9;
                  if (keys['ArrowRight'] || keys['KeyD']) player.vx += 0.9;
                  player.vx *= 0.86; player.x = Math.max(24, Math.min(W - 24, player.x + player.vx));
                  player.y = H - 56;
                  ctx.save();
                  if (shake > 0) { ctx.translate((Math.random()-0.5)*shake, (Math.random()-0.5)*shake); shake *= 0.85; if (shake < 0.3) shake = 0; }
                  ctx.fillStyle = '#fffdf7'; ctx.fillRect(0, 0, W, H);
                  ctx.strokeStyle = '#e2e8f0'; ctx.lineWidth = 1;
                  for (let gx = 0; gx < W; gx += 32) { ctx.beginPath(); ctx.moveTo(gx, 0); ctx.lineTo(gx, H); ctx.stroke(); }
                  for (let gy = 0; gy < H; gy += 32) { ctx.beginPath(); ctx.moveTo(0, gy); ctx.lineTo(W, gy); ctx.stroke(); }
                  ctx.strokeStyle = '#0f172a'; ctx.lineWidth = 3; ctx.fillStyle = '{{accent}}';
                  ctx.beginPath(); ctx.arc(player.x, player.y, player.r, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
                  for (let i = drops.length - 1; i >= 0; i--) {
                    const d = drops[i]; d.y += d.vy;
                    ctx.fillStyle = '#f59e0b'; ctx.beginPath(); ctx.arc(d.x, d.y, d.r, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
                    if (Math.hypot(d.x - player.x, d.y - player.y) < d.r + player.r) {
                      score += 10; scoreEl.textContent = 'SCORE: ' + score; shake = 6; beep(760, 0.1, 'triangle');
                      for (let p = 0; p < 12; p++) parts.push({ x: d.x, y: d.y, vx: (Math.random()-0.5)*7, vy: (Math.random()-0.5)*7, life: 22, c: '#f59e0b' });
                      drops.splice(i, 1);
                    } else if (d.y > H + 30) { drops.splice(i, 1); }
                  }
                  for (let i = parts.length - 1; i >= 0; i--) {
                    const p = parts[i]; p.x += p.vx; p.y += p.vy; p.life--;
                    ctx.fillStyle = p.c; ctx.fillRect(p.x - 3, p.y - 3, 6, 6);
                    if (p.life <= 0) parts.splice(i, 1);
                  }
                  ctx.restore();
                }
                loop();
              </script>
            </body>
            </html>
            ```
            """;

        const int chunkSize = 48;
        for (int i = 0; i < mockHtml.Length; i += chunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = mockHtml.Substring(i, Math.Min(chunkSize, mockHtml.Length - i));
            await onTextChunk(chunk).ConfigureAwait(false);
            await Task.Delay(12, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<string> StreamAnalysisAsync(
        string asrText,
        TopologyDto topology,
        DeltaDto delta,
        List<ColorLayerDto> colorLayers,
        ArchitectureIrDto? reconstructedIr,
        CanvasImagesDto? images,
        IReadOnlyList<ConversationTurnDto>? history,
        Func<string, Task> onTextChunk,
        Func<IReadOnlyList<CanvasPatchOp>, Task> onCanvasPatch,
        CancellationToken cancellationToken = default)
    {
        var settings = _options.GetSnapshot();

        var isZh = string.Equals(settings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);

        if (settings.MockMode)
        {
            return await StreamMockAsync(
                asrText,
                topology,
                delta,
                colorLayers,
                reconstructedIr,
                isZh,
                onTextChunk,
                onCanvasPatch,
                cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(settings.LlmApiKey))
        {
            throw new InvalidOperationException(isZh
                ? "LLM API Key 未配置。请在设置面板填写 Key 或开启 Mock Mode。"
                : "LLM API Key is not configured. Set the key in Settings or enable Mock Mode.");
        }

        var userPromptJson = PromptBuilder.BuildUserPrompt(
            asrText,
            topology,
            delta,
            colorLayers,
            reconstructedIr);

        var useImages = settings.SendCanvasImage &&
                        (!string.IsNullOrWhiteSpace(images?.FullImageDataUrl) ||
                         !string.IsNullOrWhiteSpace(images?.FocusCropDataUrl));

        try
        {
            return await ExecuteSseStreamAsync(
                settings,
                userPromptJson,
                useImages ? images : null,
                history,
                includeStreamOptions: true,
                onTextChunk,
                onCanvasPatch,
                cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (useImages)
        {
            // Fallback seamlessly to text-only if custom endpoint doesn't support multimodal image_url
            return await ExecuteSseStreamAsync(
                settings,
                userPromptJson,
                null,
                history,
                includeStreamOptions: true,
                onTextChunk,
                onCanvasPatch,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> ExecuteSseStreamAsync(
        AppSettingsDto settings,
        string userPromptJson,
        CanvasImagesDto? images,
        IReadOnlyList<ConversationTurnDto>? history,
        bool includeStreamOptions,
        Func<string, Task> onTextChunk,
        Func<IReadOnlyList<CanvasPatchOp>, Task> onCanvasPatch,
        CancellationToken cancellationToken)
    {
        var userContent = PromptBuilder.BuildMultimodalContent(string.Empty, userPromptJson, images);
        var messageList = new List<object>
        {
            new { role = "system", content = PromptBuilder.SystemPrompt }
        };

        if (history is not null)
        {
            foreach (var turn in history)
            {
                messageList.Add(new { role = turn.Role, content = turn.Content });
            }
        }

        messageList.Add(new { role = "user", content = userContent });
        var messages = messageList.ToArray();

        object requestBody = includeStreamOptions
            ? new
            {
                model = settings.LlmModel,
                stream = true,
                stream_options = new { include_usage = true },
                messages
            }
            : new
            {
                model = settings.LlmModel,
                stream = true,
                messages
            };

        var requestJson = JsonSerializer.Serialize(requestBody, ProtocolJson.Options);
        var (imgCount, imgBytes) = DebugTraceService.MeasureImages(images);
        var sw = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.LlmApiUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.LlmApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var errBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (includeStreamOptions && (int)response.StatusCode == 400 &&
                errBody.Contains("stream_options", StringComparison.OrdinalIgnoreCase))
            {
                return await ExecuteSseStreamAsync(
                    settings,
                    userPromptJson,
                    images,
                    history,
                    includeStreamOptions: false,
                    onTextChunk,
                    onCanvasPatch,
                    cancellationToken).ConfigureAwait(false);
            }

            sw.Stop();
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "STAGE2_LLM",
                Provider = settings.LlmProviderPreset,
                Model = settings.LlmModel,
                Endpoint = settings.LlmApiUrl,
                DurationMs = sw.ElapsedMilliseconds,
                ImageCount = imgCount,
                ImageBytes = imgBytes,
                RequestPayload = requestJson,
                ResponsePayload = errBody,
                Error = $"HTTP {(int)response.StatusCode}"
            });

            throw new HttpRequestException(
                $"LLM API returned {(int)response.StatusCode} ({response.ReasonPhrase}): {errBody}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var filter = new CanvasPatchStreamFilter();
        var rawResponseText = new StringBuilder();
        TokenUsageDto? usage = null;
        string? finishReason = null;

        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line.AsSpan(5).Trim().ToString();
            if (data == "[DONE]")
            {
                break;
            }

            if (string.IsNullOrEmpty(data))
            {
                continue;
            }

            var (token, chunkUsage, chunkFinish) = ExtractSseChunk(data);
            if (chunkUsage is not null)
            {
                usage = chunkUsage;
            }
            if (!string.IsNullOrEmpty(chunkFinish))
            {
                finishReason = chunkFinish;
            }

            if (!string.IsNullOrEmpty(token))
            {
                rawResponseText.Append(token);
                var (visibleText, patches) = filter.Push(token);
                if (!string.IsNullOrEmpty(visibleText))
                {
                    await onTextChunk(visibleText).ConfigureAwait(false);
                }

                if (patches.Count > 0)
                {
                    await onCanvasPatch(patches).ConfigureAwait(false);
                }
            }
        }

        var (remainingText, remainingPatches) = filter.Flush();
        if (!string.IsNullOrEmpty(remainingText))
        {
            await onTextChunk(remainingText).ConfigureAwait(false);
        }

        if (remainingPatches.Count > 0)
        {
            await onCanvasPatch(remainingPatches).ConfigureAwait(false);
        }

        sw.Stop();
        _trace.Record(new DebugTraceEntryDto
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Stage = "STAGE2_LLM",
            Provider = settings.LlmProviderPreset,
            Model = settings.LlmModel,
            Endpoint = settings.LlmApiUrl,
            DurationMs = sw.ElapsedMilliseconds,
            ImageCount = imgCount,
            ImageBytes = imgBytes,
            Usage = usage,
            FinishReason = finishReason,
            RequestPayload = requestJson,
            ResponsePayload = rawResponseText.ToString()
        });

        return rawResponseText.ToString();
    }

    private static (string? Token, TokenUsageDto? Usage, string? FinishReason) ExtractSseChunk(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var usage = DebugTraceService.ParseOpenAiUsage(doc.RootElement);
            string? token = null;
            string? finishReason = null;

            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("delta", out var deltaEl) &&
                    deltaEl.TryGetProperty("content", out var contentEl) &&
                    contentEl.ValueKind == JsonValueKind.String)
                {
                    token = contentEl.GetString();
                }

                if (first.TryGetProperty("finish_reason", out var frEl) &&
                    frEl.ValueKind == JsonValueKind.String)
                {
                    finishReason = frEl.GetString();
                }
            }
            else if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
                     candidates.ValueKind == JsonValueKind.Array &&
                     candidates.GetArrayLength() > 0 &&
                     candidates[0].TryGetProperty("finishReason", out var gemFrEl) &&
                     gemFrEl.ValueKind == JsonValueKind.String)
            {
                finishReason = gemFrEl.GetString();
            }

            return (token, usage, finishReason);
        }
        catch (JsonException)
        {
            // Ignore malformed keepalive or partial SSE lines
        }

        return (null, null, null);
    }

    private static async Task<string> StreamMockAsync(
        string asrText,
        TopologyDto topology,
        DeltaDto delta,
        List<ColorLayerDto> colorLayers,
        ArchitectureIrDto? reconstructedIr,
        bool isZh,
        Func<string, Task> onTextChunk,
        Func<IReadOnlyList<CanvasPatchOp>, Task> onCanvasPatch,
        CancellationToken cancellationToken)
    {
        var targetNode =
            delta.RedPenFocusedIds.Select(id => topology.Nodes.FirstOrDefault(n => n.Id == id)).FirstOrDefault(n => n is not null)
            ?? delta.CreatedIds.Select(id => topology.Nodes.FirstOrDefault(n => n.Id == id)).FirstOrDefault(n => n is not null)
            ?? topology.Nodes.FirstOrDefault();

        var targetCluster = colorLayers
            .SelectMany(l => l.Clusters)
            .FirstOrDefault(c => c.Color != "red" &&
                                 (delta.RedPenFocusedIds.Contains(c.ClusterId) || true));

        var clusterCount = colorLayers.Sum(l => l.Clusters.Count);
        var irLine = reconstructedIr is not null
            ? (isZh
                ? $"- **阶段一重构 IR**：{reconstructedIr.Summary}\n"
                : $"- **Stage-1 Reconstructed IR**: {reconstructedIr.Summary}\n")
            : string.Empty;

        var targetSummary = targetNode is not null
            ? (isZh ? $"`{targetNode.Kind}` 节点 (`{targetNode.Id}`)" : $"`{targetNode.Kind}` node (`{targetNode.Id}`)")
            : targetCluster is not null
                ? (isZh ? $"`{targetCluster.Color}` 手绘簇 (`{targetCluster.ClusterId}`)" : $"`{targetCluster.Color}` ink cluster (`{targetCluster.ClusterId}`)")
                : (isZh ? "当前画布" : "the current canvas");

        var mockMarkdown = isZh
            ? $"""
            ### 架构分析（Mock 流式输出）

            - **语音/输入**：{asrText}
            - **画布输入**：{topology.Nodes.Count} 个框节点，{topology.Edges.Count} 条连线，{clusterCount} 个手绘颜色簇
            {irLine}- **本次变更**：新增 {delta.CreatedIds.Count}，修改 {delta.ModifiedIds.Count}，红笔聚焦 {delta.RedPenFocusedIds.Count}

            #### 诊断与建议
            1. 针对 {targetSummary}：建议明确边界职责与读写隔离策略，手绘数据库字段建议补充索引与主键标识。
            2. 若存在跨服务写操作，可将非核心副作用拆分为异步队列（绿笔 / `async` 虚线箭头）以降低 P99 延迟。
            3. 已自动通过 `canvas_patch` 回写推荐标注，可在左侧画布直接确认。

            """
            : $"""
            ### Architecture Analysis (Mock Stream)

            - **Spoken / Input**: {asrText}
            - **Canvas**: {topology.Nodes.Count} box nodes, {topology.Edges.Count} edges, {clusterCount} ink color clusters
            {irLine}- **Delta**: +{delta.CreatedIds.Count} created, ~{delta.ModifiedIds.Count} modified, {delta.RedPenFocusedIds.Count} red-pen focused

            #### Diagnostics & Recommendations
            1. For {targetSummary}: clarify service boundaries and read/write isolation, and ensure hand-drawn database schemas define primary keys and indexes.
            2. Offload non-critical side effects across services into async queues (green ink / `async` dashed arrows) to protect P99 latency.
            3. Applied recommended label patch via `canvas_patch` directly onto the left canvas.

            """;

        const int chunkSize = 18;
        for (int i = 0; i < mockMarkdown.Length; i += chunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = mockMarkdown.Substring(i, Math.Min(chunkSize, mockMarkdown.Length - i));
            await onTextChunk(chunk).ConfigureAwait(false);
            await Task.Delay(35, cancellationToken).ConfigureAwait(false);
        }

        if (targetNode is not null)
        {
            var suggestedLabel = targetNode.Kind == "storage"
                ? (string.IsNullOrWhiteSpace(targetNode.Label) ? "Primary DB" : $"{targetNode.Label} [Read/Write]")
                : (string.IsNullOrWhiteSpace(targetNode.Label) ? "Core Service" : $"{targetNode.Label} [Reviewed]");

            await onCanvasPatch([
                new CanvasPatchOp
                {
                    Op = "update_label",
                    ShapeId = targetNode.Id,
                    Label = suggestedLabel
                }
            ]).ConfigureAwait(false);
        }
        else if (targetCluster is not null)
        {
            var noteLabel = targetCluster.Color == "blue"
                ? "DB Schema [Inferred]"
                : targetCluster.Color == "green"
                    ? "Async Event / Queue"
                    : "Service Logic [Reviewed]";

            await onCanvasPatch([
                new CanvasPatchOp
                {
                    Op = "add_annotation",
                    X = Math.Round(targetCluster.Bounds.X, 1),
                    Y = Math.Round(Math.Max(0, targetCluster.Bounds.Y - 48), 1),
                    Label = noteLabel
                }
            ]).ConfigureAwait(false);
        }

        return mockMarkdown;
    }
}

/// <summary>
/// Intercepts ```canvas_patch ... ``` fenced JSON blocks from streamed LLM output
/// so visible prose streams cleanly while valid patches are dispatched to the canvas.
/// </summary>
internal sealed class CanvasPatchStreamFilter
{
    private const string StartFence = "```canvas_patch";
    private const string EndFence = "```";

    private readonly StringBuilder _buffer = new();
    private bool _inPatchBlock;

    public (string VisibleText, IReadOnlyList<CanvasPatchOp> Patches) Push(string token)
    {
        _buffer.Append(token);
        return ProcessBuffer(flushAll: false);
    }

    public (string VisibleText, IReadOnlyList<CanvasPatchOp> Patches) Flush()
    {
        return ProcessBuffer(flushAll: true);
    }

    private (string VisibleText, IReadOnlyList<CanvasPatchOp> Patches) ProcessBuffer(bool flushAll)
    {
        var visible = new StringBuilder();
        var patches = new List<CanvasPatchOp>();

        while (true)
        {
            var text = _buffer.ToString();
            if (!_inPatchBlock)
            {
                int fenceIdx = text.IndexOf(StartFence, StringComparison.Ordinal);
                if (fenceIdx >= 0)
                {
                    if (fenceIdx > 0)
                    {
                        visible.Append(text, 0, fenceIdx);
                    }

                    _buffer.Remove(0, fenceIdx + StartFence.Length);
                    _inPatchBlock = true;
                    continue;
                }

                if (flushAll)
                {
                    visible.Append(text);
                    _buffer.Clear();
                }
                else
                {
                    int safeLength = FindSafeFlushLength(text, StartFence);
                    if (safeLength > 0)
                    {
                        visible.Append(text, 0, safeLength);
                        _buffer.Remove(0, safeLength);
                    }
                }
                break;
            }
            else
            {
                int endIdx = text.IndexOf(EndFence, StringComparison.Ordinal);
                if (endIdx >= 0)
                {
                    var patchJson = text[..endIdx].Trim();
                    _buffer.Remove(0, endIdx + EndFence.Length);
                    _inPatchBlock = false;
                    patches.AddRange(ParsePatches(patchJson));
                    continue;
                }

                if (flushAll)
                {
                    _buffer.Clear();
                    _inPatchBlock = false;
                }
                break;
            }
        }

        return (visible.ToString(), patches);
    }

    private static int FindSafeFlushLength(string text, string marker)
    {
        int maxPrefix = Math.Min(text.Length, marker.Length - 1);
        for (int len = maxPrefix; len > 0; len--)
        {
            if (text.EndsWith(marker[..len], StringComparison.Ordinal))
            {
                return text.Length - len;
            }
        }

        return text.Length;
    }

    private static List<CanvasPatchOp> ParsePatches(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var ops = JsonSerializer.Deserialize<List<CanvasPatchOp>>(json, ProtocolJson.Options);
            if (ops is null)
            {
                return [];
            }

            var normalized = new List<CanvasPatchOp>();
            foreach (var raw in ops)
            {
                var opName = raw.Op.Trim().ToLowerInvariant();

                // Normalize common model drift aliases (e.g. "update_layer" -> "update_label")
                if (opName is "update_label" or "update_layer" or "rename" or "rename_node")
                {
                    if (!string.IsNullOrWhiteSpace(raw.ShapeId))
                    {
                        normalized.Add(raw with { Op = "update_label" });
                    }
                    continue;
                }

                if (opName is "create_node" or "add_node")
                {
                    if (!string.IsNullOrWhiteSpace(raw.Label) || !string.IsNullOrWhiteSpace(raw.Kind))
                    {
                        normalized.Add(raw with { Op = "create_node" });
                    }
                    continue;
                }

                if (opName is "create_edge" or "add_edge" or "connect")
                {
                    if (!string.IsNullOrWhiteSpace(raw.SourceId) && !string.IsNullOrWhiteSpace(raw.TargetId))
                    {
                        normalized.Add(raw with { Op = "create_edge" });
                    }
                    continue;
                }

                if (opName == "clear_canvas")
                {
                    normalized.Add(raw with { Op = "clear_canvas" });
                    continue;
                }

                if (opName == "add_annotation")
                {
                    if (!string.IsNullOrWhiteSpace(raw.Label) && raw.X.HasValue && raw.Y.HasValue)
                    {
                        normalized.Add(raw with { Op = "add_annotation" });
                    }
                }
            }

            return normalized;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
