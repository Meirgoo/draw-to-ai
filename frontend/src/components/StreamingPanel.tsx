import { useEffect, useRef, useState } from 'react'
import {
  getTranslations,
  localizeStatusMessage,
} from '../i18n/translations'
import type {
  AppMode,
  AppSettings,
  ArchitectureIr,
  BackendState,
  CanvasPatchOp,
  DebugTraceEntry,
  DeltaPayload,
  UiLanguage,
} from '../types/protocol'

interface StreamingPanelProps {
  uiLanguage: UiLanguage
  onToggleUiLanguage: () => void
  appMode: AppMode
  onChangeMode: (mode: AppMode) => void
  onInteractionInPanel: () => void
  backendState: BackendState
  statusMessage: string
  platform: string
  mockMode: boolean
  debugLogging: boolean
  settings: AppSettings
  photinoConnected: boolean
  logDirectory: string
  debugTraces: DebugTraceEntry[]
  onToggleMockMode: (next: boolean) => void
  onToggleDebugLogging: (next: boolean) => void
  onOpenSettings: () => void
  onResetSession: () => void
  onClearTraces: () => void
  asrText: string
  asrAudioBytes: number | null
  asrIsMock: boolean
  reconstructedIr: ArchitectureIr | null
  streamText: string
  lastDelta: DeltaPayload | null
  appliedPatches: CanvasPatchOp[]
  errorMessage: string | null
  onClearOutput: () => void
  liveHtml: string
  liveRawText: string
  iframeNonce: number
  onReloadIframe: () => void
  onResetLiveHtml: () => void
}

function formatProviderSummary(
  settings: AppSettings,
  customLlmLabel: string,
): string {
  if (settings.mockMode) return 'Mock'
  const llm =
    settings.llmProviderPreset === 'google-ai-studio'
      ? 'Google AI Studio'
      : settings.llmProviderPreset === 'openai'
        ? 'OpenAI'
        : customLlmLabel
  const asr = settings.asrProvider === 'gemini' ? 'Gemini ASR' : 'Whisper'
  return `${asr} + ${llm}`
}

function formatPayloadForDisplay(raw: string): string {
  if (!raw) return '(empty)'
  const trimmed = raw.trim()
  if (trimmed.startsWith('{') || trimmed.startsWith('[')) {
    try {
      return JSON.stringify(JSON.parse(trimmed), null, 2)
    } catch {
      return raw
    }
  }
  return raw
}

export function StreamingPanel({
  uiLanguage,
  onToggleUiLanguage,
  appMode,
  onChangeMode,
  onInteractionInPanel,
  backendState,
  statusMessage,
  platform,
  mockMode,
  debugLogging,
  settings,
  photinoConnected,
  logDirectory,
  debugTraces,
  onToggleMockMode,
  onToggleDebugLogging,
  onOpenSettings,
  onResetSession,
  onClearTraces,
  asrText,
  asrAudioBytes,
  asrIsMock,
  reconstructedIr,
  streamText,
  lastDelta,
  appliedPatches,
  errorMessage,
  onClearOutput,
  liveHtml,
  liveRawText,
  iframeNonce,
  onReloadIframe,
  onResetLiveHtml,
}: StreamingPanelProps) {
  const t = getTranslations(uiLanguage)
  const scrollEndRef = useRef<HTMLDivElement | null>(null)
  const iframeRef = useRef<HTMLIFrameElement | null>(null)
  const [archTab, setArchTab] = useState<'response' | 'debug'>('response')
  const [liveTab, setLiveTab] = useState<'preview' | 'debug'>('preview')
  const [showHtmlSource, setShowHtmlSource] = useState(false)
  const [copiedNotice, setCopiedNotice] = useState(false)

  useEffect(() => {
    if (appMode === 'arch' && archTab === 'response') {
      scrollEndRef.current?.scrollIntoView({ behavior: 'smooth', block: 'end' })
    }
  }, [appMode, archTab, streamText, appliedPatches.length, reconstructedIr])

  const totalPromptTokens = debugTraces.reduce(
    (sum, item) => sum + (item.usage?.promptTokens ?? 0),
    0,
  )
  const totalCompletionTokens = debugTraces.reduce(
    (sum, item) => sum + (item.usage?.completionTokens ?? 0),
    0,
  )
  const totalTokens = debugTraces.reduce(
    (sum, item) => sum + (item.usage?.totalTokens ?? 0),
    0,
  )

  const handleCopyHtml = async () => {
    if (!liveHtml) return
    try {
      await navigator.clipboard.writeText(liveHtml)
      setCopiedNotice(true)
      setTimeout(() => setCopiedNotice(false), 1600)
    } catch {
      setShowHtmlSource(true)
    }
  }

  const renderDebugTab = () => (
    <div className="panel-body">
      <div className="card token-summary-card">
        <div className="panel-title-row">
          <span className="card-label" style={{ marginBottom: 0 }}>
            {t.panel.tokenSummary}
          </span>
          {debugTraces.length > 0 && (
            <button type="button" className="btn-link" onClick={onClearTraces}>
              {t.panel.clearLogs}
            </button>
          )}
        </div>
        <div className="delta-pills" style={{ marginTop: '6px' }}>
          <span className="pill">Prompt: {totalPromptTokens}</span>
          <span className="pill">Output: {totalCompletionTokens}</span>
          <span className="pill">Total: {totalTokens}</span>
        </div>
        {logDirectory && (
          <div className="trace-log-path">
            {t.panel.localLogDir} <code>{logDirectory}</code>
          </div>
        )}
      </div>

      {debugTraces.length === 0 ? (
        <div className="card">
          <div className="asr-text">
            {debugLogging ? t.panel.noTracesYet : t.panel.debugDisabledHint}
          </div>
        </div>
      ) : (
        debugTraces.map((trace) => (
          <div className="card trace-card" key={trace.id}>
            <div className="trace-header">
              <div>
                <span className={`trace-stage trace-stage-${trace.stage}`}>
                  {trace.stage}
                </span>{' '}
                <strong>{trace.model}</strong>
              </div>
              <span className="trace-meta">
                {trace.timestamp} · {trace.durationMs}ms
              </span>
            </div>

            <div className="delta-pills" style={{ marginTop: '6px' }}>
              {trace.usage ? (
                <>
                  <span className="pill">in: {trace.usage.promptTokens}</span>
                  <span className="pill">
                    out: {trace.usage.completionTokens}
                  </span>
                  <span className="pill">total: {trace.usage.totalTokens}</span>
                </>
              ) : (
                <span className="pill">usage: N/A</span>
              )}
              {trace.imageCount > 0 && (
                <span className="pill">
                  img: {trace.imageCount} (~
                  {(trace.imageBytes / 1024).toFixed(1)} KB)
                </span>
              )}
              {trace.finishReason && (
                <span
                  className={`pill ${
                    trace.finishReason.toLowerCase() === 'length' ||
                    trace.finishReason === 'MAX_TOKENS'
                      ? 'red'
                      : ''
                  }`}
                >
                  finish: {trace.finishReason}
                </span>
              )}
              {trace.error && <span className="pill red">{trace.error}</span>}
            </div>

            <details className="trace-details">
              <summary>{t.panel.requestLabel(trace.requestPayload.length)}</summary>
              <pre className="trace-pre">
                {formatPayloadForDisplay(trace.requestPayload)}
              </pre>
            </details>

            <details className="trace-details">
              <summary>
                {t.panel.responseLabel(trace.responsePayload.length)}
              </summary>
              <pre className="trace-pre">
                {formatPayloadForDisplay(trace.responsePayload)}
              </pre>
            </details>
          </div>
        ))
      )}
    </div>
  )

  return (
    <aside className="output-pane" onPointerDown={onInteractionInPanel}>
      <div className="panel-header">
        <div className="mode-switcher" role="tablist" aria-label={t.panel.modeAriaLabel}>
          <button
            type="button"
            role="tab"
            aria-selected={appMode === 'arch'}
            className={`mode-switch-btn ${appMode === 'arch' ? 'active' : ''}`}
            onClick={() => onChangeMode('arch')}
          >
            {t.panel.modeArch}
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={appMode === 'live'}
            className={`mode-switch-btn ${appMode === 'live' ? 'active-live' : ''}`}
            onClick={() => onChangeMode('live')}
          >
            {t.panel.modeLive}
          </button>
        </div>

        <div className="panel-title-row">
          <h1 className="panel-title">
            {appMode === 'live' ? t.panel.titleLive : t.panel.titleArch}
          </h1>
          <div className="header-actions">
            <span className={`status-badge ${backendState}`}>
              {backendState.toUpperCase()}
            </span>
            <button
              type="button"
              className="settings-btn"
              onClick={onToggleUiLanguage}
              title={t.panel.langSwitchTitle}
            >
              {uiLanguage === 'en' ? '中文' : 'EN'}
            </button>
            <button
              type="button"
              className="settings-btn"
              onClick={onOpenSettings}
              title={t.panel.settingsBtnTitle}
            >
              {t.panel.settingsBtn}
            </button>
          </div>
        </div>

        <div className="panel-meta-row">
          <span>
            {photinoConnected
              ? platform || t.panel.photinoHost
              : t.panel.browserPreview}
            {' · '}
            <strong>{formatProviderSummary(settings, t.panel.customLlm)}</strong>
          </span>
          <div style={{ display: 'flex', gap: '10px', alignItems: 'center' }}>
            <label className="mock-toggle" title={t.panel.debugTitle}>
              <input
                type="checkbox"
                checked={debugLogging}
                onChange={(e) => onToggleDebugLogging(e.target.checked)}
              />
              {t.panel.debugLabel}
            </label>
            <label className="mock-toggle" title={t.panel.mockTitle}>
              <input
                type="checkbox"
                checked={mockMode}
                onChange={(e) => onToggleMockMode(e.target.checked)}
              />
              {t.panel.mockLabel}
            </label>
          </div>
        </div>

        <div className="panel-meta-row">
          <span>{localizeStatusMessage(statusMessage, uiLanguage)}</span>
          {appMode === 'arch' ? (
            <div style={{ display: 'flex', gap: '8px' }}>
              {reconstructedIr && (
                <button
                  type="button"
                  onClick={onResetSession}
                  className="btn-link"
                  title={t.panel.resetIrTitle}
                >
                  {t.panel.resetIr}
                </button>
              )}
              {(streamText || asrText || errorMessage || reconstructedIr) && (
                <button
                  type="button"
                  onClick={onClearOutput}
                  className="btn-link"
                >
                  {t.panel.clear}
                </button>
              )}
            </div>
          ) : (
            liveHtml && (
              <button
                type="button"
                onClick={onResetLiveHtml}
                className="btn-link"
                title={t.panel.clearLiveTitle}
              >
                {t.panel.clearLive}
              </button>
            )
          )}
        </div>

        {appMode === 'arch' ? (
          <div className="panel-tabs">
            <button
              type="button"
              className={`panel-tab ${archTab === 'response' ? 'active' : ''}`}
              onClick={() => setArchTab('response')}
            >
              {t.panel.tabResponse}
            </button>
            <button
              type="button"
              className={`panel-tab ${archTab === 'debug' ? 'active' : ''}`}
              onClick={() => setArchTab('debug')}
            >
              {t.panel.tabDebug(debugTraces.length)}
            </button>
          </div>
        ) : (
          <div className="panel-tabs">
            <button
              type="button"
              className={`panel-tab ${liveTab === 'preview' ? 'active' : ''}`}
              onClick={() => setLiveTab('preview')}
            >
              {t.panel.tabPreview}
            </button>
            <button
              type="button"
              className={`panel-tab ${liveTab === 'debug' ? 'active' : ''}`}
              onClick={() => setLiveTab('debug')}
            >
              {t.panel.tabDebug(debugTraces.length)}
            </button>
          </div>
        )}
      </div>

      {appMode === 'arch' ? (
        archTab === 'response' ? (
          <div className="panel-body">
            {errorMessage && (
              <div className="error-banner">
                <strong>{t.panel.errorPrefix}</strong> {errorMessage}
              </div>
            )}

            {lastDelta && (
              <div className="card">
                <div className="card-label">{t.panel.lastPttDelta}</div>
                <div className="delta-pills">
                  <span className="pill">
                    {t.panel.deltaCreated}: {lastDelta.createdIds.length}
                  </span>
                  <span className="pill">
                    {t.panel.deltaModified}: {lastDelta.modifiedIds.length}
                  </span>
                  <span
                    className={`pill ${
                      lastDelta.redPenFocusedIds.length > 0 ? 'red' : ''
                    }`}
                  >
                    {t.panel.deltaRedFocused}:{' '}
                    {lastDelta.redPenFocusedIds.length}
                  </span>
                </div>
              </div>
            )}

            <div className="card">
              <div className="card-label">
                {t.panel.speechTranscript}{' '}
                {asrAudioBytes !== null
                  ? `(${asrAudioBytes} B WAV${asrIsMock ? ' · Mock' : ''})`
                  : ''}
              </div>
              <div className="asr-text">
                {asrText || t.panel.transcriptPlaceholder}
              </div>
            </div>

            {reconstructedIr && (
              <div className="card ir-card">
                <div className="card-label">{t.panel.reconstructedIr}</div>
                {reconstructedIr.summary && (
                  <div className="ir-summary">{reconstructedIr.summary}</div>
                )}

                <div className="ir-groups">
                  {reconstructedIr.services.length > 0 && (
                    <div className="ir-group">
                      <span className="ir-tag ir-tag-black">
                        {t.panel.irServices}
                      </span>
                      <span>
                        {reconstructedIr.services.map((s) => s.name).join(', ')}
                      </span>
                    </div>
                  )}

                  {reconstructedIr.databases.length > 0 && (
                    <div className="ir-group">
                      <span className="ir-tag ir-tag-blue">
                        {t.panel.irDatabases}
                      </span>
                      <div className="ir-db-list">
                        {reconstructedIr.databases.map((db, idx) => (
                          <div key={`${db.name}-${idx}`} className="ir-db-item">
                            <strong>{db.name}</strong>
                            {db.tables.length > 0 && (
                              <div className="ir-tables">
                                {db.tables.map((tbl, tidx) => (
                                  <div key={`${tbl.name}-${tidx}`}>
                                    <code>{tbl.name}</code>
                                    {tbl.fields.length > 0
                                      ? ` (${tbl.fields.join(', ')})`
                                      : ''}
                                  </div>
                                ))}
                              </div>
                            )}
                          </div>
                        ))}
                      </div>
                    </div>
                  )}

                  {reconstructedIr.asyncComponents.length > 0 && (
                    <div className="ir-group">
                      <span className="ir-tag ir-tag-green">
                        {t.panel.irAsyncExt}
                      </span>
                      <span>
                        {reconstructedIr.asyncComponents
                          .map((a) => a.name)
                          .join(', ')}
                      </span>
                    </div>
                  )}

                  {reconstructedIr.relations.length > 0 && (
                    <div className="ir-group">
                      <span className="ir-tag">{t.panel.irRelations}</span>
                      <div className="ir-tables">
                        {reconstructedIr.relations.map((r, idx) => (
                          <div key={idx}>
                            <code>{r.from}</code> → <code>{r.to}</code> ({r.kind})
                          </div>
                        ))}
                      </div>
                    </div>
                  )}
                </div>
              </div>
            )}

            <div className="card" style={{ flex: 1, minHeight: '200px' }}>
              <div className="card-label">{t.panel.streamingResponse}</div>
              <div className="stream-content">
                {streamText || t.panel.streamingPlaceholder}
              </div>

              {appliedPatches.length > 0 && (
                <div style={{ marginTop: '10px' }}>
                  <div className="card-label">{t.panel.appliedPatches}</div>
                  {appliedPatches.map((p, idx) => (
                    <div
                      className="patch-item"
                      key={`${p.shapeId ?? idx}-${idx}`}
                    >
                      <code>{p.op}</code>
                      {p.op === 'clear_canvas' ? (
                        ` → ${t.panel.clearedCanvasOp}`
                      ) : (
                        <>
                          {' '}
                          → <strong>{p.label || p.relation || 'edge'}</strong>
                          {p.op === 'create_edge'
                            ? ` (${p.sourceId} → ${p.targetId})`
                            : p.shapeId
                              ? ` (${p.shapeId})`
                              : ` @(${p.x}, ${p.y})`}
                        </>
                      )}
                    </div>
                  ))}
                </div>
              )}
              <div ref={scrollEndRef} />
            </div>
          </div>
        ) : (
          renderDebugTab()
        )
      ) : liveTab === 'preview' ? (
        <div className="live-pane-body">
          <div className="live-toolbar">
            <button
              type="button"
              className="btn-secondary btn-xs"
              disabled={!liveHtml}
              onClick={() => {
                onReloadIframe()
                requestAnimationFrame(() => iframeRef.current?.focus())
              }}
              title={t.panel.restartIframeTitle}
            >
              {t.panel.restartIframe}
            </button>

            <button
              type="button"
              className="btn-secondary btn-xs"
              disabled={!liveHtml}
              onClick={handleCopyHtml}
              title={t.panel.copyHtmlTitle}
            >
              {copiedNotice ? t.panel.copiedHtml : t.panel.copyHtml}
            </button>

            <button
              type="button"
              className={`btn-secondary btn-xs ${showHtmlSource ? 'btn-active-outline' : ''}`}
              disabled={!liveHtml && !liveRawText}
              onClick={() => setShowHtmlSource((v) => !v)}
              title={t.panel.viewHtmlTitle}
            >
              {showHtmlSource ? t.panel.backToPreview : t.panel.viewHtml}
            </button>

            {backendState === 'streaming' && (
              <span className="live-streaming-pill">
                {t.panel.generatingChars(liveRawText.length)}
              </span>
            )}
          </div>

          {errorMessage && (
            <div className="error-banner" style={{ margin: '6px 10px 0' }}>
              <strong>{t.panel.errorPrefix}</strong> {errorMessage}
            </div>
          )}

          {asrText && (
            <div className="live-asr-strip" title={asrText}>
              <strong>{t.panel.instructionLabel}</strong> {asrText}
            </div>
          )}

          <div className="live-stage">
            {showHtmlSource ? (
              <pre className="live-source-view">
                {liveHtml || liveRawText || t.panel.noHtmlYet}
              </pre>
            ) : liveHtml ? (
              <iframe
                ref={iframeRef}
                key={iframeNonce}
                srcDoc={liveHtml}
                sandbox="allow-scripts"
                className="live-iframe"
                title={t.panel.livePreviewTitle}
                onFocus={onInteractionInPanel}
              />
            ) : (
              <div className="live-empty-state">
                <div className="live-empty-title">{t.panel.liveEmptyTitle}</div>
                <p>
                  {t.panel.liveEmptyDesc1Prefix}
                  <code>Space</code>
                  {t.panel.liveEmptyDesc1Suffix}
                </p>
                <p>{t.panel.liveEmptyDesc2}</p>
              </div>
            )}
          </div>
        </div>
      ) : (
        renderDebugTab()
      )}
    </aside>
  )
}
