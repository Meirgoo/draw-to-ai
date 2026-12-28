import { useCallback, useEffect, useRef, useState } from 'react'
import {
  DefaultColorStyle,
  DefaultDashStyle,
  type Editor,
  GeoShapeGeoStyle,
  type TLShapeId,
  Tldraw,
  react,
} from 'tldraw'
import {
  type ModelDiscoveryState,
  SettingsModal,
} from './components/SettingsModal'
import { StreamingPanel } from './components/StreamingPanel'
import { getTranslations } from './i18n/translations'
import {
  isPhotinoHost,
  sendToBackend,
  subscribeBackendMessages,
} from './services/photinoBridge'
import type {
  AppMode,
  AppSettings,
  ArchitectureIr,
  BackendState,
  CanvasPatchOp,
  DebugTraceEntry,
  DeltaPayload,
  EdgeRelation,
  LlmProviderPreset,
  SemanticTool,
  UiLanguage,
} from './types/protocol'
import {
  applyCanvasPatches,
  captureCanvasImages,
  computeRedPenIntersections,
  extractColorLayers,
  extractHtmlFromResponse,
  extractTopology,
} from './utils/canvasTopology'

function getInitialUiLanguage(): UiLanguage {
  try {
    const saved = localStorage.getItem('draw-to-ai-ui-lang')
    if (saved === 'zh' || saved === 'en') return saved
  } catch {
    // Ignore storage access failure
  }
  return 'en'
}

const DEFAULT_SETTINGS: AppSettings = {
  uiLanguage: getInitialUiLanguage(),
  mockMode: true,
  asrProvider: 'whisper',
  asrLanguage: 'auto',
  whisperApiUrl: 'https://api.openai.com/v1/audio/transcriptions',
  whisperApiKey: '',
  whisperModel: 'whisper-1',
  geminiApiBaseUrl: 'https://generativelanguage.googleapis.com/v1beta',
  geminiApiKey: '',
  geminiAsrModel: 'gemini-3.5-flash-lite',
  llmProviderPreset: 'openai',
  llmApiUrl: 'https://api.openai.com/v1/chat/completions',
  llmApiKey: '',
  llmModel: 'gpt-4o-mini',
  sendCanvasImage: true,
  enableTwoStageIr: false,
  enableDebugLogging: true,
}

export default function App() {
  const editorRef = useRef<Editor | null>(null)
  const canvasPaneRef = useRef<HTMLDivElement | null>(null)
  const lastFocusedZoneRef = useRef<'canvas' | 'panel'>('canvas')

  const [appMode, setAppMode] = useState<AppMode>('arch')
  const appModeRef = useRef<AppMode>('arch')

  const [activeTool, setActiveTool] = useState<SemanticTool>('service')
  const [arrowRelation, setArrowRelation] = useState<EdgeRelation>('sync')
  const activeToolRef = useRef<SemanticTool>('service')
  const arrowRelationRef = useRef<EdgeRelation>('sync')

  const [isRecording, setIsRecording] = useState(false)
  const isPttActiveRef = useRef(false)
  const pttCancelledByEscRef = useRef(false)

  const [isSettingsOpen, setIsSettingsOpen] = useState(false)
  const isSettingsOpenRef = useRef(false)
  const [settings, setSettings] = useState<AppSettings>(DEFAULT_SETTINGS)
  const settingsRef = useRef<AppSettings>(DEFAULT_SETTINGS)
  const [configFilePath, setConfigFilePath] = useState('')
  const [logDirectory, setLogDirectory] = useState('')
  const [debugTraces, setDebugTraces] = useState<DebugTraceEntry[]>([])
  const [llmDiscovery, setLlmDiscovery] = useState<ModelDiscoveryState>({
    models: [],
    loading: false,
    seq: 0,
  })
  const [geminiAsrDiscovery, setGeminiAsrDiscovery] =
    useState<ModelDiscoveryState>({
      models: [],
      loading: false,
      seq: 0,
    })

  const createdIdsRef = useRef<Set<string>>(new Set())
  const modifiedIdsRef = useRef<Set<string>>(new Set())
  const redPenFocusedIdsRef = useRef<Set<string>>(new Set())
  const lastRedDrawShapeIdRef = useRef<TLShapeId | null>(null)
  const isApplyingPatchRef = useRef(false)

  const [redFocusCount, setRedFocusCount] = useState(0)
  const [photinoConnected] = useState(() => isPhotinoHost())
  const [backendState, setBackendState] = useState<BackendState>('idle')
  const [statusMessage, setStatusMessage] = useState('Initializing...')
  const [platform, setPlatform] = useState('')
  const [mockMode, setMockMode] = useState(true)
  const [debugLogging, setDebugLogging] = useState(true)
  const [uiLanguage, setUiLanguage] = useState<UiLanguage>(getInitialUiLanguage)
  const uiLanguageRef = useRef<UiLanguage>(uiLanguage)
  const t = getTranslations(uiLanguage)
  const [asrText, setAsrText] = useState('')
  const [asrAudioBytes, setAsrAudioBytes] = useState<number | null>(null)
  const [asrIsMock, setAsrIsMock] = useState(false)
  const [reconstructedIr, setReconstructedIr] =
    useState<ArchitectureIr | null>(null)
  const [streamText, setStreamText] = useState('')
  const [lastDelta, setLastDelta] = useState<DeltaPayload | null>(null)
  const [appliedPatches, setAppliedPatches] = useState<CanvasPatchOp[]>([])
  const [errorMessage, setErrorMessage] = useState<string | null>(null)

  const [liveHtml, setLiveHtml] = useState('')
  const liveHtmlRef = useRef('')
  const liveStreamBufferRef = useRef('')
  const [liveRawText, setLiveRawText] = useState('')
  const [iframeNonce, setIframeNonce] = useState(0)

  useEffect(() => {
    isSettingsOpenRef.current = isSettingsOpen
  }, [isSettingsOpen])

  useEffect(() => {
    settingsRef.current = settings
  }, [settings])

  useEffect(() => {
    liveHtmlRef.current = liveHtml
  }, [liveHtml])

  useEffect(() => {
    uiLanguageRef.current = uiLanguage
    document.documentElement.lang = uiLanguage === 'zh' ? 'zh-CN' : 'en'
    try {
      localStorage.setItem('draw-to-ai-ui-lang', uiLanguage)
    } catch {
      // Ignore storage error
    }
  }, [uiLanguage])

  const selectSemanticTool = useCallback(
    (tool: SemanticTool, overrideRelation?: EdgeRelation) => {
      const editor = editorRef.current
      const nextRelation = overrideRelation ?? arrowRelationRef.current

      activeToolRef.current = tool
      lastFocusedZoneRef.current = 'canvas'
      setActiveTool(tool)

      if (!editor) return

      editor.run(() => {
        switch (tool) {
          case 'select':
            editor.setCurrentTool('select')
            break
          case 'service':
            editor.setStyleForNextShapes(GeoShapeGeoStyle, 'rectangle')
            editor.setStyleForNextShapes(DefaultColorStyle, 'black')
            editor.setStyleForNextShapes(DefaultDashStyle, 'solid')
            editor.setCurrentTool('geo')
            break
          case 'storage':
            editor.setStyleForNextShapes(GeoShapeGeoStyle, 'rectangle')
            editor.setStyleForNextShapes(DefaultColorStyle, 'blue')
            editor.setStyleForNextShapes(DefaultDashStyle, 'solid')
            editor.setCurrentTool('geo')
            break
          case 'arrow':
            editor.setStyleForNextShapes(DefaultColorStyle, 'black')
            editor.setStyleForNextShapes(
              DefaultDashStyle,
              nextRelation === 'async' ? 'dashed' : 'solid',
            )
            editor.setCurrentTool('arrow')
            break
          case 'red_pen':
            editor.setStyleForNextShapes(DefaultColorStyle, 'red')
            editor.setStyleForNextShapes(DefaultDashStyle, 'draw')
            editor.setCurrentTool('draw')
            break
          case 'pen_black':
            editor.setStyleForNextShapes(DefaultColorStyle, 'black')
            editor.setStyleForNextShapes(DefaultDashStyle, 'draw')
            editor.setCurrentTool('draw')
            break
          case 'pen_blue':
            editor.setStyleForNextShapes(DefaultColorStyle, 'blue')
            editor.setStyleForNextShapes(DefaultDashStyle, 'draw')
            editor.setCurrentTool('draw')
            break
          case 'pen_green':
            editor.setStyleForNextShapes(DefaultColorStyle, 'green')
            editor.setStyleForNextShapes(DefaultDashStyle, 'draw')
            editor.setCurrentTool('draw')
            break
          case 'eraser':
            editor.setCurrentTool('eraser')
            break
          case 'text':
            editor.setStyleForNextShapes(DefaultColorStyle, 'black')
            editor.setCurrentTool('text')
            break
        }
      })
    },
    [],
  )

  const handleChangeMode = useCallback(
    (nextMode: AppMode) => {
      appModeRef.current = nextMode
      setAppMode(nextMode)

      if (nextMode === 'live') {
        if (
          activeToolRef.current === 'service' ||
          activeToolRef.current === 'storage' ||
          activeToolRef.current === 'arrow'
        ) {
          selectSemanticTool('pen_black')
        }
      } else {
        if (activeToolRef.current === 'eraser') {
          selectSemanticTool('service')
        }
      }
    },
    [selectSemanticTool],
  )

  const handleClearCanvas = useCallback(() => {
    lastFocusedZoneRef.current = 'canvas'
    const editor = editorRef.current
    if (!editor) return
    const ids = Array.from(editor.getCurrentPageShapeIds())
    if (ids.length > 0) {
      editor.deleteShapes(ids)
    }
    createdIdsRef.current.clear()
    modifiedIdsRef.current.clear()
    redPenFocusedIdsRef.current.clear()
    setRedFocusCount(0)
  }, [])

  const handleToggleArrowRelation = useCallback(() => {
    const next: EdgeRelation =
      arrowRelationRef.current === 'sync' ? 'async' : 'sync'
    arrowRelationRef.current = next
    setArrowRelation(next)
    selectSemanticTool('arrow', next)
  }, [selectSemanticTool])

  // Subscribe to Photino backend WebMessages
  useEffect(() => {
    const unsubscribe = subscribeBackendMessages((msg) => {
      switch (msg.type) {
        case 'STATUS':
          setBackendState(msg.state)
          setStatusMessage(msg.message ?? msg.state)
          setMockMode(msg.mockMode)
          setPlatform(msg.platform)
          if (msg.state !== 'error') {
            setErrorMessage(null)
          }
          break
        case 'SETTINGS_SYNC':
          setSettings(msg.settings)
          setMockMode(msg.settings.mockMode)
          setDebugLogging(msg.settings.enableDebugLogging)
          setUiLanguage(msg.settings.uiLanguage === 'zh' ? 'zh' : 'en')
          setConfigFilePath(msg.configFilePath)
          setLogDirectory(msg.logDirectory)
          break
        case 'MODELS_RESULT': {
          const setter =
            msg.target === 'gemini_asr'
              ? setGeminiAsrDiscovery
              : setLlmDiscovery
          setter((prev) => ({
            models: msg.models,
            recommendedModel: msg.recommendedModel,
            loading: false,
            error: msg.error,
            seq: prev.seq + 1,
          }))
          break
        }
        case 'DEBUG_TRACE':
          setDebugTraces((prev) => [...prev, msg.entry])
          break
        case 'IR_UPDATED':
          setReconstructedIr(msg.ir)
          break
        case 'ASR_RESULT':
          setAsrText(msg.text)
          setAsrAudioBytes(msg.audioBytes)
          setAsrIsMock(msg.isMock)
          break
        case 'STREAM_CHUNK':
          if (msg.mode === 'live') {
            if (msg.chunk) {
              liveStreamBufferRef.current += msg.chunk
              setLiveRawText(liveStreamBufferRef.current)
            }
            if (msg.done) {
              const currentT = getTranslations(uiLanguageRef.current)
              if (msg.truncated) {
                setErrorMessage(currentT.errors.liveTruncated(msg.finishReason))
              } else {
                const extracted = extractHtmlFromResponse(
                  liveStreamBufferRef.current,
                )
                if (extracted) {
                  liveHtmlRef.current = extracted
                  setLiveHtml(extracted)
                  setIframeNonce((n) => n + 1)
                } else {
                  setErrorMessage(currentT.errors.liveMissingHtml)
                }
              }
            }
          } else if (msg.chunk) {
            setStreamText((prev) => prev + msg.chunk)
          }
          break
        case 'CANVAS_PATCH': {
          const editor = editorRef.current
          if (editor && msg.patches.length > 0) {
            if (msg.patches.some((p) => p.op === 'clear_canvas')) {
              setReconstructedIr(null)
            }
            isApplyingPatchRef.current = true
            try {
              const applied = applyCanvasPatches(editor, msg.patches)
              if (applied.length > 0) {
                setAppliedPatches((prev) => [...prev, ...applied])
              }
            } finally {
              isApplyingPatchRef.current = false
            }
          }
          break
        }
        case 'ERROR':
          setErrorMessage(msg.message)
          setBackendState('error')
          break
      }
    })

    sendToBackend({ type: 'CLIENT_READY' })
    return unsubscribe
  }, [])

  const cancelPtt = useCallback(() => {
    if (!isPttActiveRef.current) return
    isPttActiveRef.current = false
    pttCancelledByEscRef.current = true
    setIsRecording(false)
    createdIdsRef.current.clear()
    modifiedIdsRef.current.clear()
    redPenFocusedIdsRef.current.clear()
    setRedFocusCount(0)
    sendToBackend({ type: 'PTT_CANCEL' })
  }, [])

  const commitPtt = useCallback(async () => {
    if (!isPttActiveRef.current) return
    isPttActiveRef.current = false
    setIsRecording(false)

    const editor = editorRef.current
    if (!editor) return

    const mode = appModeRef.current
    const topology = extractTopology(editor)
    const { colorLayers, redFocusBounds, redClusterHits } =
      extractColorLayers(editor)

    for (const hitId of redClusterHits) {
      redPenFocusedIdsRef.current.add(hitId)
    }

    const delta: DeltaPayload = {
      createdIds: Array.from(createdIdsRef.current),
      modifiedIds: Array.from(modifiedIdsRef.current),
      redPenFocusedIds: Array.from(redPenFocusedIdsRef.current),
    }

    createdIdsRef.current.clear()
    modifiedIdsRef.current.clear()
    redPenFocusedIdsRef.current.clear()
    setRedFocusCount(0)

    setErrorMessage(null)
    if (mode === 'live') {
      liveStreamBufferRef.current = ''
      setLiveRawText('')
    } else {
      setLastDelta(delta)
      setStreamText('')
      setAppliedPatches([])
    }

    let images = undefined
    if (mode === 'live' || settingsRef.current.sendCanvasImage) {
      try {
        // In live mode, send 1 crisp full-canvas PNG to avoid doubling image tokens
        const allowFocusCrop = mode === 'arch'
        images = await captureCanvasImages(
          editor,
          redFocusBounds,
          allowFocusCrop,
        )
      } catch (err) {
        console.warn('[CanvasExport] Failed to export canvas image:', err)
      }
    }

    sendToBackend({
      type: 'PTT_COMMIT',
      mode,
      currentHtml: mode === 'live' ? liveHtmlRef.current || undefined : undefined,
      topology,
      delta,
      colorLayers,
      images,
    })
  }, [])

  // Keyboard shortcuts + Spacebar PTT while left canvas is focused (disabled inside right iframe)
  useEffect(() => {
    const isCanvasFocused = () => {
      const active = document.activeElement
      if (active?.tagName === 'IFRAME') return false
      if (lastFocusedZoneRef.current !== 'canvas') return false
      const pane = canvasPaneRef.current
      if (!pane) return false
      return active === document.body || pane.contains(active)
    }

    const isTyping = (target: EventTarget | null) => {
      if (isSettingsOpenRef.current) return true
      const editor = editorRef.current
      if (editor?.getEditingShapeId() !== null) return true
      if (!(target instanceof HTMLElement)) return false
      const tag = target.tagName
      return (
        tag === 'INPUT' ||
        tag === 'TEXTAREA' ||
        tag === 'SELECT' ||
        target.isContentEditable
      )
    }

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && isSettingsOpenRef.current) {
        e.preventDefault()
        setIsSettingsOpen(false)
        return
      }

      if (isTyping(e.target)) return

      if (e.key === 'Escape' && isPttActiveRef.current) {
        e.preventDefault()
        e.stopPropagation()
        cancelPtt()
        return
      }

      if (e.code === 'Space') {
        if (!isCanvasFocused()) return
        e.preventDefault()
        e.stopPropagation()

        if (
          e.repeat ||
          isPttActiveRef.current ||
          pttCancelledByEscRef.current
        ) {
          return
        }

        isPttActiveRef.current = true
        setIsRecording(true)
        createdIdsRef.current.clear()
        modifiedIdsRef.current.clear()
        sendToBackend({ type: 'PTT_START' })
        return
      }

      if (!isCanvasFocused() || e.metaKey || e.ctrlKey || e.altKey) {
        return
      }

      if (appModeRef.current === 'arch') {
        if (e.key === '1') {
          e.preventDefault()
          e.stopPropagation()
          selectSemanticTool('service')
          return
        }
        if (e.key === '2') {
          e.preventDefault()
          e.stopPropagation()
          selectSemanticTool('storage')
          return
        }
        if (e.key === '3') {
          e.preventDefault()
          e.stopPropagation()
          if (activeToolRef.current === 'arrow') {
            handleToggleArrowRelation()
          } else {
            selectSemanticTool('arrow')
          }
          return
        }
      }

      if (e.key === '4') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('red_pen')
      } else if (e.key === '5') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('pen_black')
      } else if (e.key === '6') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('pen_blue')
      } else if (e.key === '7') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('pen_green')
      } else if (e.key === 'e' || e.key === 'E') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('eraser')
      } else if (e.key === 't' || e.key === 'T') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('text')
      } else if (e.key === 'v' || e.key === 'V' || e.key === 'Escape') {
        e.preventDefault()
        e.stopPropagation()
        selectSemanticTool('select')
      }
    }

    const onKeyUp = (e: KeyboardEvent) => {
      if (e.code === 'Space') {
        if (pttCancelledByEscRef.current) {
          e.preventDefault()
          e.stopPropagation()
          pttCancelledByEscRef.current = false
          return
        }
        if (isPttActiveRef.current) {
          e.preventDefault()
          e.stopPropagation()
          void commitPtt()
        }
      }
    }

    const onBlur = () => {
      if (document.activeElement?.tagName === 'IFRAME') {
        lastFocusedZoneRef.current = 'panel'
      }
      pttCancelledByEscRef.current = false
      if (isPttActiveRef.current) {
        void commitPtt()
      }
    }

    window.addEventListener('keydown', onKeyDown, { capture: true })
    window.addEventListener('keyup', onKeyUp, { capture: true })
    window.addEventListener('blur', onBlur)
    return () => {
      window.removeEventListener('keydown', onKeyDown, { capture: true })
      window.removeEventListener('keyup', onKeyUp, { capture: true })
      window.removeEventListener('blur', onBlur)
    }
  }, [cancelPtt, commitPtt, handleToggleArrowRelation, selectSemanticTool])

  const storeCleanupRef = useRef<(() => void) | null>(null)

  const handleMount = useCallback(
    (editor: Editor) => {
      editorRef.current = editor
      selectSemanticTool(
        appModeRef.current === 'live' ? 'pen_black' : 'service',
      )

      storeCleanupRef.current?.()
      const stopToolSync = react('sync-semantic-tool', () => {
        const currentToolId = editor.getCurrentToolId()
        if (currentToolId === 'select' && activeToolRef.current !== 'select') {
          activeToolRef.current = 'select'
          setActiveTool('select')
        }
      })

      const unlistenStore = editor.store.listen(
        (entry) => {
          if (isApplyingPatchRef.current) return

          for (const record of Object.values(entry.changes.added)) {
            if (record.typeName !== 'shape') continue
            if (record.type === 'draw' && record.props.color === 'red') {
              lastRedDrawShapeIdRef.current = record.id
              continue
            }
            if (isPttActiveRef.current) {
              createdIdsRef.current.add(record.id)
            }
          }

          for (const [, after] of Object.values(entry.changes.updated)) {
            if (after.typeName !== 'shape') continue
            if (after.type === 'draw' && after.props.color === 'red') {
              lastRedDrawShapeIdRef.current = after.id
              continue
            }
            if (
              isPttActiveRef.current &&
              !createdIdsRef.current.has(after.id)
            ) {
              modifiedIdsRef.current.add(after.id)
            }
          }
        },
        { source: 'user', scope: 'document' },
      )

      storeCleanupRef.current = () => {
        stopToolSync()
        unlistenStore()
      }
    },
    [selectSemanticTool],
  )

  useEffect(() => {
    return () => {
      storeCleanupRef.current?.()
    }
  }, [])

  const handleCanvasPointerUp = useCallback(() => {
    const editor = editorRef.current
    const drawId = lastRedDrawShapeIdRef.current
    if (!editor || !drawId) return

    if (
      activeToolRef.current === 'red_pen' ||
      editor.getCurrentToolId() === 'draw'
    ) {
      lastRedDrawShapeIdRef.current = null
      requestAnimationFrame(() => {
        const hits = computeRedPenIntersections(editor, drawId)
        const { redClusterHits } = extractColorLayers(editor)
        for (const id of [...hits, ...redClusterHits]) {
          redPenFocusedIdsRef.current.add(id)
        }
        setRedFocusCount(redPenFocusedIdsRef.current.size)
      })
    }
  }, [])

  return (
    <div className="app-shell">
      <div
        ref={canvasPaneRef}
        tabIndex={0}
        onPointerUp={handleCanvasPointerUp}
        onPointerDown={() => {
          lastFocusedZoneRef.current = 'canvas'
          canvasPaneRef.current?.focus()
        }}
        className={`canvas-pane ${isRecording ? 'is-recording' : ''}`}
      >
        <div
          className="semantic-toolbar"
          onPointerDown={(e) => e.stopPropagation()}
        >
          <button
            type="button"
            className={`tool-btn ${activeTool === 'select' ? 'active' : ''}`}
            onClick={() => selectSemanticTool('select')}
            title={t.toolbar.selectTitle}
          >
            <span className="tool-kbd">V</span>
            <span>{t.toolbar.select}</span>
          </button>

          {appMode === 'arch' && (
            <>
              <button
                type="button"
                className={`tool-btn ${activeTool === 'service' ? 'active' : ''}`}
                onClick={() => selectSemanticTool('service')}
                title={t.toolbar.serviceTitle}
              >
                <span className="tool-kbd">1</span>
                <span className="swatch swatch-service" />
                <span>{t.toolbar.service}</span>
              </button>

              <button
                type="button"
                className={`tool-btn ${activeTool === 'storage' ? 'active' : ''}`}
                onClick={() => selectSemanticTool('storage')}
                title={t.toolbar.storageTitle}
              >
                <span className="tool-kbd">2</span>
                <span className="swatch swatch-storage" />
                <span>{t.toolbar.storage}</span>
              </button>

              <button
                type="button"
                className={`tool-btn ${activeTool === 'arrow' ? 'active' : ''}`}
                onClick={() =>
                  activeTool === 'arrow'
                    ? handleToggleArrowRelation()
                    : selectSemanticTool('arrow')
                }
                title={t.toolbar.arrowTitle}
              >
                <span className="tool-kbd">3</span>
                <span>{arrowRelation === 'sync' ? '⟶ sync' : '⇢ async'}</span>
              </button>

              <span className="toolbar-divider" />
            </>
          )}

          <button
            type="button"
            className={`tool-btn ${activeTool === 'red_pen' ? 'active-red' : ''}`}
            onClick={() => selectSemanticTool('red_pen')}
            title={t.toolbar.redPenTitle}
          >
            <span className="tool-kbd">4</span>
            <span className="swatch swatch-red" />
            <span>{t.toolbar.redPen}</span>
          </button>

          <button
            type="button"
            className={`tool-btn ${activeTool === 'pen_black' ? 'active' : ''}`}
            onClick={() => selectSemanticTool('pen_black')}
            title={t.toolbar.blackPenTitle}
          >
            <span className="tool-kbd">5</span>
            <span className="swatch swatch-pen-black" />
            <span>{t.toolbar.blackPen}</span>
          </button>

          <button
            type="button"
            className={`tool-btn ${activeTool === 'pen_blue' ? 'active' : ''}`}
            onClick={() => selectSemanticTool('pen_blue')}
            title={t.toolbar.bluePenTitle}
          >
            <span className="tool-kbd">6</span>
            <span className="swatch swatch-pen-blue" />
            <span>{t.toolbar.bluePen}</span>
          </button>

          <button
            type="button"
            className={`tool-btn ${activeTool === 'pen_green' ? 'active' : ''}`}
            onClick={() => selectSemanticTool('pen_green')}
            title={t.toolbar.greenPenTitle}
          >
            <span className="tool-kbd">7</span>
            <span className="swatch swatch-pen-green" />
            <span>{t.toolbar.greenPen}</span>
          </button>

          {appMode === 'live' && (
            <button
              type="button"
              className={`tool-btn ${activeTool === 'eraser' ? 'active' : ''}`}
              onClick={() => selectSemanticTool('eraser')}
              title={t.toolbar.eraserTitle}
            >
              <span className="tool-kbd">E</span>
              <span>{t.toolbar.eraser}</span>
            </button>
          )}

          <button
            type="button"
            className={`tool-btn ${activeTool === 'text' ? 'active' : ''}`}
            onClick={() => selectSemanticTool('text')}
            title={t.toolbar.textTitle}
          >
            <span className="tool-kbd">T</span>
            <span>{t.toolbar.text}</span>
          </button>

          {appMode === 'live' && (
            <>
              <span className="toolbar-divider" />
              <button
                type="button"
                className="tool-btn tool-btn-danger"
                onClick={handleClearCanvas}
                title={t.toolbar.clearCanvasTitle}
              >
                <span>{t.toolbar.clearCanvas}</span>
              </button>
            </>
          )}
        </div>

        <Tldraw
          hideUi
          persistenceKey="draw-to-ai-canvas-v1"
          onMount={handleMount}
        />

        <div className={`ptt-hud ${isRecording ? 'recording' : ''}`}>
          <span className="ptt-dot" />
          <span>
            {isRecording
              ? t.hud.recording
              : appMode === 'live'
                ? t.hud.idleLive
                : t.hud.idleArch}
          </span>
          {redFocusCount > 0 && (
            <span style={{ color: '#fca5a5', fontWeight: 600 }}>
              {t.hud.redFocusCount(redFocusCount)}
            </span>
          )}
        </div>
      </div>

      <StreamingPanel
        uiLanguage={uiLanguage}
        onToggleUiLanguage={() => {
          const next: UiLanguage = uiLanguage === 'en' ? 'zh' : 'en'
          setUiLanguage(next)
          setSettings((prev) => ({ ...prev, uiLanguage: next }))
          sendToBackend({ type: 'SET_UI_LANGUAGE', uiLanguage: next })
        }}
        appMode={appMode}
        onChangeMode={handleChangeMode}
        onInteractionInPanel={() => {
          lastFocusedZoneRef.current = 'panel'
        }}
        backendState={backendState}
        statusMessage={statusMessage}
        platform={platform}
        mockMode={mockMode}
        debugLogging={debugLogging}
        settings={settings}
        photinoConnected={photinoConnected}
        logDirectory={logDirectory}
        debugTraces={debugTraces}
        onToggleMockMode={(next) => {
          setMockMode(next)
          setSettings((prev) => ({ ...prev, mockMode: next }))
          sendToBackend({ type: 'SET_MOCK_MODE', mockMode: next })
        }}
        onToggleDebugLogging={(next) => {
          setDebugLogging(next)
          setSettings((prev) => ({ ...prev, enableDebugLogging: next }))
          sendToBackend({ type: 'SET_DEBUG_LOGGING', debugLogging: next })
        }}
        onOpenSettings={() => {
          sendToBackend({ type: 'GET_SETTINGS' })
          setIsSettingsOpen(true)
        }}
        onResetSession={() => {
          setReconstructedIr(null)
          sendToBackend({ type: 'RESET_SESSION' })
        }}
        onClearTraces={() => setDebugTraces([])}
        asrText={asrText}
        asrAudioBytes={asrAudioBytes}
        asrIsMock={asrIsMock}
        reconstructedIr={reconstructedIr}
        streamText={streamText}
        lastDelta={lastDelta}
        appliedPatches={appliedPatches}
        errorMessage={errorMessage}
        onClearOutput={() => {
          setAsrText('')
          setAsrAudioBytes(null)
          setStreamText('')
          setAppliedPatches([])
          setLastDelta(null)
          setErrorMessage(null)
        }}
        liveHtml={liveHtml}
        liveRawText={liveRawText}
        iframeNonce={iframeNonce}
        onReloadIframe={() => setIframeNonce((n) => n + 1)}
        onResetLiveHtml={() => {
          liveHtmlRef.current = ''
          liveStreamBufferRef.current = ''
          setLiveHtml('')
          setLiveRawText('')
        }}
      />

      <SettingsModal
        open={isSettingsOpen}
        settings={settings}
        configFilePath={configFilePath}
        llmDiscovery={llmDiscovery}
        geminiAsrDiscovery={geminiAsrDiscovery}
        onFetchModels={(target, apiUrl, apiKey, preset?: LlmProviderPreset) => {
          const setter =
            target === 'gemini_asr' ? setGeminiAsrDiscovery : setLlmDiscovery
          setter((prev) => ({ ...prev, loading: true, error: undefined }))
          sendToBackend({
            type: 'FETCH_MODELS',
            target,
            apiUrl,
            apiKey,
            preset,
          })
        }}
        onClose={() => setIsSettingsOpen(false)}
        onSave={(next) => {
          setSettings(next)
          setMockMode(next.mockMode)
          setDebugLogging(next.enableDebugLogging)
          setUiLanguage(next.uiLanguage)
          sendToBackend({ type: 'SAVE_SETTINGS', settings: next })
        }}
      />
    </div>
  )
}
