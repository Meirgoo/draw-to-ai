using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DrawToAi.Backend.Models;

namespace DrawToAi.Backend.Services;

public sealed record ConversationTurnDto(
    string Role,
    string Content,
    string Timestamp);

internal sealed record PersistedSessionState
{
    public ArchitectureIrDto? CurrentIr { get; init; }
    public List<ConversationTurnDto> History { get; init; } = [];
}

public sealed class ArchitectureIrService
{
    private const int MaxHistoryTurns = 6; // up to 3 user+assistant pairs

    private const string ReconstructionSystemPrompt = """
        You are an Architecture Sketch-to-IR (Intermediate Representation) compiler.
        Your job is to inspect the user's whiteboard drawing (both the canvas image and the color-layered cluster metadata/typed topology) and reconstruct a clean, canonical JSON Architecture IR.

        Color Layer Semantics:
        - Black strokes / Black geo boxes: Services, business logic, APIs, workers
        - Blue strokes / Blue geo boxes: Databases, schemas, tables, and indented/listed fields (e.g. users -> id, email, role)
        - Green strokes / Dashed arrows: Async events, message queues, external webhooks/APIs
        - Red strokes: User attention / focus circles / pointers (NOT architectural components themselves; identify what they point to or circle)

        Output ONLY a single valid JSON object matching this exact schema (no markdown fences, no commentary):
        {
          "summary": "Brief 1-sentence summary of the reconstructed architecture",
          "services": [{ "name": "AuthService", "sourceRef": "shape:...|cluster:...|handdrawn", "role": "Handles login" }],
          "databases": [
            {
              "name": "MainDB",
              "sourceRef": "shape:...|cluster:...",
              "tables": [{ "name": "users", "fields": ["id", "email", "password_hash"] }]
            }
          ],
          "asyncComponents": [{ "name": "OrderQueue", "sourceRef": "cluster:...", "kind": "queue|event|external" }],
          "relations": [{ "from": "AuthService", "to": "users.id", "kind": "sync|async|read|write", "detail": "lookup user" }],
          "focusedItems": ["Names or IDs of items circled/pointed by red pen"]
        }

        Preserve previously reconstructed elements from previousIr if still present in the canvas/image, and refine or add details seen in the latest drawing and spoken request.
        """;

    private readonly HttpClient _httpClient;
    private readonly AppOptions _options;
    private readonly DebugTraceService _trace;
    private readonly string _sessionFilePath;
    private readonly object _stateLock = new();
    private ArchitectureIrDto? _currentIr;
    private List<ConversationTurnDto> _history = [];

    public ArchitectureIrService(HttpClient httpClient, AppOptions options, DebugTraceService trace)
    {
        _httpClient = httpClient;
        _options = options;
        _trace = trace;

        var configDir = Path.GetDirectoryName(options.ConfigFilePath) ?? AppContext.BaseDirectory;
        _sessionFilePath = Path.Combine(configDir, "session.json");
        TryLoadFromDisk();
    }

    public ArchitectureIrDto? GetCurrentIr()
    {
        lock (_stateLock)
        {
            return _currentIr;
        }
    }

    public IReadOnlyList<ConversationTurnDto> GetHistorySnapshot()
    {
        lock (_stateLock)
        {
            return _history.ToList();
        }
    }

    public void AppendTurn(string userRequestSummary, string assistantResponse)
    {
        lock (_stateLock)
        {
            var now = DateTime.Now.ToString("O");
            if (!string.IsNullOrWhiteSpace(userRequestSummary))
            {
                _history.Add(new ConversationTurnDto("user", TruncateForHistory(userRequestSummary, 300), now));
            }

            var proseOnly = StripCanvasPatchBlocks(assistantResponse);
            if (!string.IsNullOrWhiteSpace(proseOnly))
            {
                _history.Add(new ConversationTurnDto("assistant", TruncateForHistory(proseOnly, 450), now));
            }

            if (_history.Count > MaxHistoryTurns)
            {
                _history = _history.Skip(_history.Count - MaxHistoryTurns).ToList();
            }

            SaveToDiskUnsafe();
        }
    }

    private static string StripCanvasPatchBlocks(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        const string startMarker = "```canvas_patch";
        var idx = text.IndexOf(startMarker, StringComparison.Ordinal);
        return idx >= 0 ? text[..idx].Trim() : text.Trim();
    }

    public void Reset()
    {
        lock (_stateLock)
        {
            _currentIr = null;
            _history.Clear();
            SaveToDiskUnsafe();
        }
    }

    public async Task<ArchitectureIrDto> ReconstructAsync(
        string asrText,
        TopologyDto topology,
        List<ColorLayerDto> colorLayers,
        DeltaDto delta,
        CanvasImagesDto? images,
        CancellationToken cancellationToken = default)
    {
        var settings = _options.GetSnapshot();
        var previousIr = GetCurrentIr();

        if (settings.MockMode)
        {
            var mockIr = BuildMockIr(topology, colorLayers, delta, previousIr);
            SetCurrentIr(mockIr);
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "STAGE1_IR",
                Provider = "Mock",
                Model = "mock-ir",
                Endpoint = "local://mock",
                DurationMs = 5,
                RequestPayload = JsonSerializer.Serialize(new { asrText, delta, colorLayers, topology }, ProtocolJson.Options),
                ResponsePayload = JsonSerializer.Serialize(mockIr, ProtocolJson.PrettyOptions)
            });
            return mockIr;
        }

        if (string.IsNullOrWhiteSpace(settings.LlmApiKey))
        {
            var isZh = string.Equals(settings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);
            throw new InvalidOperationException(isZh
                ? "LLM API Key 未配置，无法执行服务端架构 IR 重构。"
                : "LLM API Key is not configured; cannot run server-side Architecture IR reconstruction.");
        }

        var metadataJson = JsonSerializer.Serialize(new
        {
            spokenRequest = asrText,
            previousIr,
            delta,
            colorLayers,
            topology
        }, ProtocolJson.Options);

        var useImages = settings.SendCanvasImage &&
                        (!string.IsNullOrWhiteSpace(images?.FullImageDataUrl) ||
                         !string.IsNullOrWhiteSpace(images?.FocusCropDataUrl));

        try
        {
            var ir = await CallIrEndpointAsync(settings, metadataJson, useImages ? images : null, cancellationToken)
                .ConfigureAwait(false);
            SetCurrentIr(ir);
            return ir;
        }
        catch (HttpRequestException) when (useImages)
        {
            var ir = await CallIrEndpointAsync(settings, metadataJson, null, cancellationToken)
                .ConfigureAwait(false);
            SetCurrentIr(ir);
            return ir;
        }
    }

    private void SetCurrentIr(ArchitectureIrDto ir)
    {
        lock (_stateLock)
        {
            _currentIr = ir;
            SaveToDiskUnsafe();
        }
    }

    private void TryLoadFromDisk()
    {
        try
        {
            if (!File.Exists(_sessionFilePath))
            {
                return;
            }

            var json = File.ReadAllText(_sessionFilePath);
            var loaded = JsonSerializer.Deserialize<PersistedSessionState>(json, ProtocolJson.Options);
            if (loaded is not null)
            {
                _currentIr = loaded.CurrentIr;
                _history = loaded.History ?? [];
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ArchitectureIrService] Failed to load session: {ex.Message}");
        }
    }

    private void SaveToDiskUnsafe()
    {
        try
        {
            var dir = Path.GetDirectoryName(_sessionFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var state = new PersistedSessionState
            {
                CurrentIr = _currentIr,
                History = _history
            };
            var json = JsonSerializer.Serialize(state, ProtocolJson.PrettyOptions);
            var tmp = _sessionFilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _sessionFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ArchitectureIrService] Failed to save session: {ex.Message}");
        }
    }

    private static string TruncateForHistory(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..maxChars] + "...";

    private async Task<ArchitectureIrDto> CallIrEndpointAsync(
        AppSettingsDto settings,
        string metadataJson,
        CanvasImagesDto? images,
        CancellationToken cancellationToken)
    {
        object userContent = PromptBuilder.BuildMultimodalContent(
            "Reconstruct the current architecture canvas into the canonical JSON Architecture IR.",
            metadataJson,
            images);

        var requestBody = new
        {
            model = settings.LlmModel,
            stream = false,
            temperature = 0.1,
            messages = new object[]
            {
                new { role = "system", content = ReconstructionSystemPrompt },
                new { role = "user", content = userContent }
            }
        };

        var requestJson = JsonSerializer.Serialize(requestBody, ProtocolJson.Options);
        var (imgCount, imgBytes) = DebugTraceService.MeasureImages(images);
        var sw = System.Diagnostics.Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Post, settings.LlmApiUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.LlmApiKey);
        request.Content = new StringContent(
            requestJson,
            Encoding.UTF8,
            "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        sw.Stop();

        if (!response.IsSuccessStatusCode)
        {
            _trace.Record(new DebugTraceEntryDto
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Stage = "STAGE1_IR",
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
                $"Stage-1 IR reconstruction returned {(int)response.StatusCode}: {body}");
        }

        TokenUsageDto? usage = null;
        try
        {
            using var usageDoc = JsonDocument.Parse(body);
            usage = DebugTraceService.ParseOpenAiUsage(usageDoc.RootElement);
        }
        catch (JsonException)
        {
            // Ignore usage parse failure
        }

        var contentText = ExtractNonStreamingContent(body);
        _trace.Record(new DebugTraceEntryDto
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Stage = "STAGE1_IR",
            Provider = settings.LlmProviderPreset,
            Model = settings.LlmModel,
            Endpoint = settings.LlmApiUrl,
            DurationMs = sw.ElapsedMilliseconds,
            ImageCount = imgCount,
            ImageBytes = imgBytes,
            Usage = usage,
            RequestPayload = requestJson,
            ResponsePayload = string.IsNullOrWhiteSpace(contentText) ? body : contentText
        });

        var cleanedJson = StripJsonFences(contentText);

        try
        {
            var parsed = JsonSerializer.Deserialize<ArchitectureIrDto>(cleanedJson, ProtocolJson.Options);
            if (parsed is not null)
            {
                return parsed;
            }
        }
        catch (JsonException)
        {
            // Fall through with partial summary
        }

        return new ArchitectureIrDto
        {
            Summary = string.IsNullOrWhiteSpace(contentText) ? "IR reconstruction completed." : contentText.Trim()
        };
    }

    private static string ExtractNonStreamingContent(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        if (doc.RootElement.TryGetProperty("choices", out var choices) &&
            choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0 &&
            choices[0].TryGetProperty("message", out var msg) &&
            msg.TryGetProperty("content", out var contentEl) &&
            contentEl.ValueKind == JsonValueKind.String)
        {
            return contentEl.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string StripJsonFences(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
            {
                trimmed = trimmed[..lastFence];
            }
        }

        return trimmed.Trim();
    }

    private static ArchitectureIrDto BuildMockIr(
        TopologyDto topology,
        List<ColorLayerDto> colorLayers,
        DeltaDto delta,
        ArchitectureIrDto? previousIr)
    {
        var services = topology.Nodes
            .Where(n => n.Kind == "service")
            .Select(n => new IrServiceDto
            {
                Name = string.IsNullOrWhiteSpace(n.Label) ? $"Service({n.Id[^6..]})" : n.Label,
                SourceRef = n.Id,
                Role = "Typed geo service node"
            })
            .ToList();

        var databases = topology.Nodes
            .Where(n => n.Kind == "storage")
            .Select(n => new IrDatabaseDto
            {
                Name = string.IsNullOrWhiteSpace(n.Label) ? $"Storage({n.Id[^6..]})" : n.Label,
                SourceRef = n.Id,
                Tables = []
            })
            .ToList();

        var asyncComponents = new List<IrAsyncComponentDto>();

        foreach (var layer in colorLayers)
        {
            foreach (var cluster in layer.Clusters)
            {
                switch (cluster.Color)
                {
                    case "black":
                        services.Add(new IrServiceDto
                        {
                            Name = $"Handdrawn Service ({cluster.ClusterId})",
                            SourceRef = cluster.ClusterId,
                            Role = $"{cluster.StrokeCount} black strokes"
                        });
                        break;
                    case "blue":
                        databases.Add(new IrDatabaseDto
                        {
                            Name = $"Handdrawn DB ({cluster.ClusterId})",
                            SourceRef = cluster.ClusterId,
                            Tables =
                            [
                                new IrTableDto
                                {
                                    Name = "inferred_table",
                                    Fields = ["id", "created_at (enable Live Vision API for OCR)"]
                                }
                            ]
                        });
                        break;
                    case "green":
                        asyncComponents.Add(new IrAsyncComponentDto
                        {
                            Name = $"Handdrawn Async ({cluster.ClusterId})",
                            SourceRef = cluster.ClusterId,
                            Kind = "queue/external"
                        });
                        break;
                }
            }
        }

        var relations = topology.Edges.Select(e => new IrRelationDto
        {
            From = e.SourceId ?? "unattached",
            To = e.TargetId ?? "unattached",
            Kind = e.Relation,
            Detail = e.Label
        }).ToList();

        var totalClusters = colorLayers.Sum(l => l.Clusters.Count);
        return new ArchitectureIrDto
        {
            Summary = $"Reconstructed {services.Count} services, {databases.Count} databases, {asyncComponents.Count} async nodes ({totalClusters} hand-drawn color clusters; previous IR: {(previousIr is null ? "none" : "merged")}).",
            Services = services,
            Databases = databases,
            AsyncComponents = asyncComponents,
            Relations = relations,
            FocusedItems = delta.RedPenFocusedIds
        };
    }
}
