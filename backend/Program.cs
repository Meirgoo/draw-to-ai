using System.Runtime.InteropServices;
using System.Text.Json;
using DrawToAi.Backend.Audio;
using DrawToAi.Backend.Models;
using DrawToAi.Backend.Services;
using Photino.NET;

namespace DrawToAi.Backend;

internal static class Program
{
    private static readonly object SendLock = new();
    private static readonly SemaphoreSlim PipelineGate = new(1, 1);

    [STAThread]
    private static void Main(string[] args)
    {
#if DEBUG
        using var devServer = new FrontendDevServer();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => devServer.Dispose();
        Console.CancelKeyPress += (_, _) => devServer.Dispose();
        devServer.EnsureStartedAsync().GetAwaiter().GetResult();
#endif

        var options = new AppOptions();
        var debugTrace = new DebugTraceService(options);
        using var httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        var whisperService = new WhisperService(httpClient, options, debugTrace);
        var irService = new ArchitectureIrService(httpClient, options, debugTrace);
        var llmService = new LlmStreamingService(httpClient, options, debugTrace);
        var modelDiscoveryService = new ModelDiscoveryService(httpClient);
        var audioRecorder = AudioRecorderFactory.Create();
        var platformLabel = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "Windows (NAudio)"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? "macOS (SoX/CliWrap)"
                : RuntimeInformation.OSDescription;

        bool isClosing = false;
        CancellationTokenSource? activeTurnCts = null;

        var window = new PhotinoWindow()
            .SetTitle("Draw-to-AI")
            .SetUseOsDefaultSize(false)
            .SetSize(1440, 900)
            .SetMinWidth(960)
            .SetMinHeight(640)
            .Center();

        void Send(object payload)
        {
            if (isClosing)
            {
                return;
            }

            var json = JsonSerializer.Serialize(payload, ProtocolJson.Options);
            lock (SendLock)
            {
                if (!isClosing)
                {
                    window.SendWebMessage(json);
                }
            }
        }

        void ShutdownResources()
        {
            isClosing = true;
            try
            {
                activeTurnCts?.Cancel();
            }
            catch
            {
                // Ignore cancellation errors during shutdown
            }

            try
            {
                audioRecorder.AbortImmediate();
            }
            catch
            {
                // Ignore audio abort errors during shutdown
            }
#if DEBUG
            devServer.Dispose();
#endif
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => ShutdownResources();
        Console.CancelKeyPress += (_, _) => ShutdownResources();

        debugTrace.AttachUiSink(entry => Send(new DebugTraceMessage(entry)));

        window.RegisterWindowClosingHandler((_, _) =>
        {
            ShutdownResources();
            return false;
        });

        window.RegisterWebMessageReceivedHandler((_, rawMessage) =>
        {
            IncomingMessage? msg;
            try
            {
                msg = JsonSerializer.Deserialize<IncomingMessage>(rawMessage, ProtocolJson.Options);
            }
            catch (Exception ex)
            {
                Send(new ErrorMessage($"Invalid WebMessage JSON: {ex.Message}"));
                return;
            }

            if (msg is null || string.IsNullOrWhiteSpace(msg.Type))
            {
                return;
            }

            if (msg.Type == "FETCH_MODELS")
            {
                _ = Task.Run(async () =>
                {
                    var target = msg.Target ?? "llm";
                    try
                    {
                        var (models, recommended) = await modelDiscoveryService
                            .ListModelsAsync(
                                target,
                                msg.ApiUrl ?? string.Empty,
                                msg.ApiKey ?? string.Empty,
                                msg.Preset,
                                options.GetSnapshot().UiLanguage)
                            .ConfigureAwait(false);
                        Send(new ModelsResultMessage(target, models, recommended));
                    }
                    catch (Exception ex)
                    {
                        Send(new ModelsResultMessage(target, [], null, ex.Message));
                    }
                });
                return;
            }

            _ = Task.Run(async () =>
            {
                await PipelineGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    switch (msg.Type)
                    {
                        case "CLIENT_READY":
                            Send(new SettingsSyncMessage(options.GetSnapshot(), options.ConfigFilePath, debugTrace.LogDirectory));
                            if (irService.GetCurrentIr() is { } savedIr)
                            {
                                Send(new IrUpdatedMessage(savedIr));
                            }
                            Send(new StatusMessage("idle", "Connected to Photino host", options.MockMode, platformLabel));
                            break;

                        case "GET_SETTINGS":
                            Send(new SettingsSyncMessage(options.GetSnapshot(), options.ConfigFilePath, debugTrace.LogDirectory));
                            break;

                        case "SAVE_SETTINGS":
                            if (msg.Settings is not null)
                            {
                                var updated = options.Update(msg.Settings);
                                Send(new SettingsSyncMessage(updated, options.ConfigFilePath, debugTrace.LogDirectory));
                                Send(new StatusMessage(
                                    "idle",
                                    updated.MockMode ? "Settings saved (Mock Mode)" : "Settings saved (Live API Mode)",
                                    updated.MockMode,
                                    platformLabel));
                            }
                            break;

                        case "SET_MOCK_MODE":
                            if (msg.MockMode.HasValue)
                            {
                                var updated = options.SetMockMode(msg.MockMode.Value);
                                Send(new SettingsSyncMessage(updated, options.ConfigFilePath, debugTrace.LogDirectory));
                            }
                            Send(new StatusMessage(
                                "idle",
                                options.MockMode ? "Mock Mode enabled" : "Live API Mode enabled",
                                options.MockMode,
                                platformLabel));
                            break;

                        case "SET_DEBUG_LOGGING":
                            if (msg.DebugLogging.HasValue)
                            {
                                var updated = options.SetDebugLogging(msg.DebugLogging.Value);
                                Send(new SettingsSyncMessage(updated, options.ConfigFilePath, debugTrace.LogDirectory));
                                Send(new StatusMessage(
                                    "idle",
                                    updated.EnableDebugLogging ? "Debug logging enabled" : "Debug logging disabled",
                                    updated.MockMode,
                                    platformLabel));
                            }
                            break;

                        case "SET_UI_LANGUAGE":
                            if (!string.IsNullOrWhiteSpace(msg.UiLanguage))
                            {
                                var updated = options.SetUiLanguage(msg.UiLanguage);
                                Send(new SettingsSyncMessage(updated, options.ConfigFilePath, debugTrace.LogDirectory));
                            }
                            break;

                        case "PTT_START":
                            activeTurnCts?.Cancel();
                            activeTurnCts?.Dispose();
                            activeTurnCts = new CancellationTokenSource();

                            try
                            {
                                await audioRecorder.StartAsync(activeTurnCts.Token).ConfigureAwait(false);
                                Send(new StatusMessage("recording", "Recording audio...", options.MockMode, platformLabel));
                            }
                            catch (Exception ex)
                            {
                                // Space key is the send signal; continue in canvas-only mode if mic/sox is unavailable.
                                Send(new StatusMessage(
                                    "recording",
                                    $"Space held (audio unavailable: {ex.Message})",
                                    options.MockMode,
                                    platformLabel));
                            }
                            break;

                        case "RESET_SESSION":
                            irService.Reset();
                            Send(new StatusMessage("idle", "Architecture IR memory cleared", options.MockMode, platformLabel));
                            break;

                        case "PTT_CANCEL":
                            activeTurnCts?.Cancel();
                            if (audioRecorder.IsRecording)
                            {
                                try
                                {
                                    _ = await audioRecorder.StopAndGetWavBytesAsync(CancellationToken.None).ConfigureAwait(false);
                                }
                                catch
                                {
                                    // Ignore stop errors when aborting recording
                                }
                            }
                            Send(new StatusMessage("idle", "Recording cancelled (Esc)", options.MockMode, platformLabel));
                            break;

                        case "PTT_COMMIT":
                            var turnToken = activeTurnCts?.Token ?? CancellationToken.None;
                            byte[] wavBytes = [];
                            string? audioCaptureWarning = null;

                            if (audioRecorder.IsRecording)
                            {
                                try
                                {
                                    wavBytes = await audioRecorder.StopAndGetWavBytesAsync(turnToken).ConfigureAwait(false);
                                }
                                catch (Exception ex)
                                {
                                    audioCaptureWarning = ex.Message;
                                }
                            }

                            var mode = string.Equals(msg.Mode, "live", StringComparison.OrdinalIgnoreCase)
                                ? "live"
                                : "arch";
                            var topology = msg.Topology ?? new TopologyDto();
                            var delta = msg.Delta ?? new DeltaDto();
                            var colorLayers = msg.ColorLayers ?? [];
                            var images = msg.Images;
                            var currentSettings = options.GetSnapshot();

                            try
                            {
                                var hasAudio = wavBytes.Length > 44;
                                Send(new StatusMessage(
                                    "transcribing",
                                    hasAudio
                                        ? "Transcribing speech..."
                                        : (audioCaptureWarning is not null
                                            ? $"No audio captured ({audioCaptureWarning}); sending canvas..."
                                            : "No audio captured; sending canvas context..."),
                                    options.MockMode,
                                    platformLabel));

                                var (asrText, isMockAsr) = await whisperService
                                    .TranscribeAsync(wavBytes, topology, delta, mode, turnToken)
                                    .ConfigureAwait(false);

                                Send(new AsrResultMessage(asrText, wavBytes.Length, isMockAsr));

                                if (mode == "live")
                                {
                                    Send(new StatusMessage("streaming", "Generating live interactive prototype...", options.MockMode, platformLabel));

                                    var (truncated, finishReason) = await llmService.StreamLivePrototypeAsync(
                                        asrText,
                                        images,
                                        msg.CurrentHtml,
                                        chunk =>
                                        {
                                            Send(new StreamChunkMessage(chunk, false, "live"));
                                            return Task.CompletedTask;
                                        },
                                        turnToken).ConfigureAwait(false);

                                    Send(new StreamChunkMessage(string.Empty, true, "live", truncated, finishReason));
                                    if (truncated)
                                    {
                                        var reason = finishReason ?? "incomplete_html";
                                        var isZh = string.Equals(currentSettings.UiLanguage, "zh", StringComparison.OrdinalIgnoreCase);
                                        Send(new ErrorMessage(isZh
                                            ? $"生成代码被截断（finish_reason: {reason}），已拦截注入 iframe 以避免白屏。可在「调试日志」或「查看 HTML」排查，或重试。"
                                            : $"Generated output was truncated (finish_reason: {reason}); blocked iframe injection to keep the previous working view. Inspect Debug Logs / View HTML or retry."));
                                        Send(new StatusMessage("error", $"Output truncated ({reason})", options.MockMode, platformLabel));
                                    }
                                    else
                                    {
                                        Send(new StatusMessage("idle", "Live prototype updated", options.MockMode, platformLabel));
                                    }
                                    break;
                                }

                                ArchitectureIrDto? reconstructedIr = irService.GetCurrentIr();
                                var hasCanvasContent =
                                    topology.Nodes.Count > 0 ||
                                    topology.Edges.Count > 0 ||
                                    colorLayers.Count > 0 ||
                                    !string.IsNullOrWhiteSpace(images?.FullImageDataUrl);

                                var didStage1 = false;
                                if (currentSettings.EnableTwoStageIr && hasCanvasContent)
                                {
                                    Send(new StatusMessage(
                                        "reconstructing",
                                        "Reconstructing sketch & color layers into Architecture IR...",
                                        options.MockMode,
                                        platformLabel));

                                    reconstructedIr = await irService
                                        .ReconstructAsync(asrText, topology, colorLayers, delta, images, turnToken)
                                        .ConfigureAwait(false);

                                    didStage1 = true;
                                    Send(new IrUpdatedMessage(reconstructedIr));
                                }

                                Send(new StatusMessage("streaming", "Streaming architecture response...", options.MockMode, platformLabel));

                                // Stage 1 already parsed the full canvas PNG into reconstructedIr;
                                // avoid re-sending the full PNG in Stage 2 (keep only focus crop if present).
                                var stage2Images = didStage1 && currentSettings.SendCanvasImage && images is not null
                                    ? images with { FullImageDataUrl = null }
                                    : images;

                                var history = irService.GetHistorySnapshot();
                                var fullAssistantReply = await llmService.StreamAnalysisAsync(
                                    asrText,
                                    topology,
                                    delta,
                                    colorLayers,
                                    reconstructedIr,
                                    stage2Images,
                                    history,
                                    chunk =>
                                    {
                                        Send(new StreamChunkMessage(chunk, false));
                                        return Task.CompletedTask;
                                    },
                                    patches =>
                                    {
                                        if (patches.Count > 0)
                                        {
                                            if (patches.Any(p => p.Op.Equals("clear_canvas", StringComparison.OrdinalIgnoreCase)))
                                            {
                                                irService.Reset();
                                            }
                                            Send(new CanvasPatchMessage(patches));
                                        }
                                        return Task.CompletedTask;
                                    },
                                    turnToken).ConfigureAwait(false);

                                if (!options.MockMode)
                                {
                                    irService.AppendTurn(asrText, fullAssistantReply);
                                }

                                Send(new StreamChunkMessage(string.Empty, true));
                                Send(new StatusMessage("idle", "Done", options.MockMode, platformLabel));
                            }
                            catch (OperationCanceledException)
                            {
                                Send(new StatusMessage("idle", "Cancelled", options.MockMode, platformLabel));
                            }
                            catch (Exception ex)
                            {
                                Send(new ErrorMessage(ex.Message));
                                Send(new StatusMessage("error", ex.Message, options.MockMode, platformLabel));
                            }
                            break;
                    }
                }
                finally
                {
                    PipelineGate.Release();
                }
            });
        });

#if DEBUG
        window.Load(FrontendDevServer.DevServerUrl);
#else
        var indexPath = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html");
        window.Load(indexPath);
#endif

        try
        {
            window.WaitForClose();
        }
        finally
        {
            ShutdownResources();
        }
    }
}
