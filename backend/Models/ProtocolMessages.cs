using System.Text.Json;
using System.Text.Json.Serialization;

namespace DrawToAi.Backend.Models;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static readonly JsonSerializerOptions PrettyOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };
}

public sealed record AppSettingsDto
{
    // "en" | "zh"
    public string UiLanguage { get; init; } = "en";
    public bool MockMode { get; init; } = true;

    // "whisper" | "gemini"
    public string AsrProvider { get; init; } = "whisper";
    // "auto" | "zh" | "zh-en" | "en" | "ja"
    public string AsrLanguage { get; init; } = "auto";

    public string WhisperApiUrl { get; init; } = "https://api.openai.com/v1/audio/transcriptions";
    public string WhisperApiKey { get; init; } = string.Empty;
    public string WhisperModel { get; init; } = "whisper-1";

    public string GeminiApiBaseUrl { get; init; } = "https://generativelanguage.googleapis.com/v1beta";
    public string GeminiApiKey { get; init; } = string.Empty;
    public string GeminiAsrModel { get; init; } = "gemini-3.5-flash-lite";

    // "openai" | "google-ai-studio" | "custom"
    public string LlmProviderPreset { get; init; } = "openai";
    public string LlmApiUrl { get; init; } = "https://api.openai.com/v1/chat/completions";
    public string LlmApiKey { get; init; } = string.Empty;
    public string LlmModel { get; init; } = "gpt-4o-mini";

    public bool SendCanvasImage { get; init; } = true;
    public bool EnableTwoStageIr { get; init; } = false;
    public bool EnableDebugLogging { get; init; } = true;
}

public sealed record IncomingMessage
{
    public string Type { get; init; } = string.Empty;
    public string? Mode { get; init; } // "arch" | "live"
    public string? CurrentHtml { get; init; }
    public TopologyDto? Topology { get; init; }
    public DeltaDto? Delta { get; init; }
    public List<ColorLayerDto>? ColorLayers { get; init; }
    public CanvasImagesDto? Images { get; init; }
    public bool? MockMode { get; init; }
    public bool? DebugLogging { get; init; }
    public string? UiLanguage { get; init; }
    public AppSettingsDto? Settings { get; init; }
    public string? Target { get; init; }
    public string? ApiUrl { get; init; }
    public string? ApiKey { get; init; }
    public string? Preset { get; init; }
}

public sealed record DiscoveredModelDto(
    string Id,
    string DisplayName,
    string? Version = null);

public sealed record ModelsResultMessage(
    string Target,
    IReadOnlyList<DiscoveredModelDto> Models,
    string? RecommendedModel,
    string? Error = null)
{
    public string Type => "MODELS_RESULT";
}

public sealed record TopologyDto
{
    public List<TopologyNodeDto> Nodes { get; init; } = [];
    public List<TopologyEdgeDto> Edges { get; init; } = [];
}

public sealed record TopologyNodeDto
{
    public string Id { get; init; } = string.Empty;
    public string Kind { get; init; } = "service"; // "service" | "storage"
    public string Label { get; init; } = string.Empty;
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
}

public sealed record TopologyEdgeDto
{
    public string Id { get; init; } = string.Empty;
    public string? SourceId { get; init; }
    public string? TargetId { get; init; }
    public string Relation { get; init; } = "sync"; // "sync" | "async"
    public string Label { get; init; } = string.Empty;
}

public sealed record DeltaDto
{
    public List<string> CreatedIds { get; init; } = [];
    public List<string> ModifiedIds { get; init; } = [];
    public List<string> RedPenFocusedIds { get; init; } = [];
}

public sealed record BoundsDto
{
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
}

public sealed record ColorClusterDto
{
    public string ClusterId { get; init; } = string.Empty;
    public string Color { get; init; } = "black";
    public string SemanticRole { get; init; } = string.Empty;
    public BoundsDto Bounds { get; init; } = new();
    public int StrokeCount { get; init; }
    public List<string> OverlapsNodeIds { get; init; } = [];
    public List<string> OverlapsClusterIds { get; init; } = [];
}

public sealed record ColorLayerDto
{
    public string Color { get; init; } = "black";
    public string SemanticRole { get; init; } = string.Empty;
    public List<ColorClusterDto> Clusters { get; init; } = [];
}

public sealed record CanvasImagesDto
{
    public string? FullImageDataUrl { get; init; }
    public string? FocusCropDataUrl { get; init; }
}

public sealed record ArchitectureIrDto
{
    public string Summary { get; init; } = string.Empty;
    public List<IrServiceDto> Services { get; init; } = [];
    public List<IrDatabaseDto> Databases { get; init; } = [];
    public List<IrAsyncComponentDto> AsyncComponents { get; init; } = [];
    public List<IrRelationDto> Relations { get; init; } = [];
    public List<string> FocusedItems { get; init; } = [];
}

public sealed record IrServiceDto
{
    public string Name { get; init; } = string.Empty;
    public string? SourceRef { get; init; }
    public string? Role { get; init; }
}

public sealed record IrDatabaseDto
{
    public string Name { get; init; } = string.Empty;
    public string? SourceRef { get; init; }
    public List<IrTableDto> Tables { get; init; } = [];
}

public sealed record IrTableDto
{
    public string Name { get; init; } = string.Empty;
    public List<string> Fields { get; init; } = [];
}

public sealed record IrAsyncComponentDto
{
    public string Name { get; init; } = string.Empty;
    public string? SourceRef { get; init; }
    public string? Kind { get; init; }
}

public sealed record IrRelationDto
{
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;
    public string Kind { get; init; } = "sync";
    public string? Detail { get; init; }
}

public sealed record IrUpdatedMessage(ArchitectureIrDto Ir)
{
    public string Type => "IR_UPDATED";
}

public sealed record CanvasPatchOp
{
    // "update_label" | "add_annotation" | "create_node" | "create_edge" | "clear_canvas"
    public string Op { get; init; } = "update_label";
    public string? ShapeId { get; init; }
    public string? RefId { get; init; }
    public string? Kind { get; init; } // "service" | "storage"
    public string Label { get; init; } = string.Empty;
    public double? X { get; init; }
    public double? Y { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }
    public string? SourceId { get; init; }
    public string? TargetId { get; init; }
    public string? Relation { get; init; } // "sync" | "async"
    public string? Color { get; init; }
}

public sealed record StatusMessage(
    string State,
    string? Message,
    bool MockMode,
    string Platform)
{
    public string Type => "STATUS";
}

public sealed record SettingsSyncMessage(
    AppSettingsDto Settings,
    string ConfigFilePath,
    string LogDirectory)
{
    public string Type => "SETTINGS_SYNC";
}

public sealed record TokenUsageDto(
    int PromptTokens,
    int CompletionTokens,
    int TotalTokens);

public sealed record DebugTraceEntryDto
{
    public string Id { get; init; } = string.Empty;
    public string Timestamp { get; init; } = string.Empty;
    public string Stage { get; init; } = string.Empty; // "ASR" | "STAGE1_IR" | "STAGE2_LLM"
    public string Provider { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Endpoint { get; init; } = string.Empty;
    public long DurationMs { get; init; }
    public int ImageCount { get; init; }
    public int ImageBytes { get; init; }
    public TokenUsageDto? Usage { get; init; }
    public string RequestPayload { get; init; } = string.Empty;
    public string ResponsePayload { get; init; } = string.Empty;
    public string? FinishReason { get; init; }
    public string? Error { get; init; }
}

public sealed record DebugTraceMessage(DebugTraceEntryDto Entry)
{
    public string Type => "DEBUG_TRACE";
}

public sealed record AsrResultMessage(
    string Text,
    int AudioBytes,
    bool IsMock)
{
    public string Type => "ASR_RESULT";
}

public sealed record StreamChunkMessage(
    string Chunk,
    bool Done,
    string Mode = "arch",
    bool Truncated = false,
    string? FinishReason = null)
{
    public string Type => "STREAM_CHUNK";
}

public sealed record CanvasPatchMessage(
    IReadOnlyList<CanvasPatchOp> Patches)
{
    public string Type => "CANVAS_PATCH";
}

public sealed record ErrorMessage(string Message)
{
    public string Type => "ERROR";
}
