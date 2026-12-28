export type UiLanguage = 'en' | 'zh'
export type AppMode = 'arch' | 'live'
export type NodeKind = 'service' | 'storage'
export type EdgeRelation = 'sync' | 'async'
export type SemanticTool =
  | 'select'
  | 'service'
  | 'storage'
  | 'arrow'
  | 'red_pen'
  | 'pen_black'
  | 'pen_blue'
  | 'pen_green'
  | 'eraser'
  | 'text'

export type AsrProvider = 'whisper' | 'gemini'
export type AsrLanguage = 'auto' | 'zh' | 'zh-en' | 'en' | 'ja'
export type LlmProviderPreset = 'openai' | 'google-ai-studio' | 'custom'

export interface AppSettings {
  uiLanguage: UiLanguage
  mockMode: boolean
  asrProvider: AsrProvider
  asrLanguage: AsrLanguage
  whisperApiUrl: string
  whisperApiKey: string
  whisperModel: string
  geminiApiBaseUrl: string
  geminiApiKey: string
  geminiAsrModel: string
  llmProviderPreset: LlmProviderPreset
  llmApiUrl: string
  llmApiKey: string
  llmModel: string
  sendCanvasImage: boolean
  enableTwoStageIr: boolean
  enableDebugLogging: boolean
}

export interface TokenUsage {
  promptTokens: number
  completionTokens: number
  totalTokens: number
}

export interface DebugTraceEntry {
  id: string
  timestamp: string
  stage: string
  provider: string
  model: string
  endpoint: string
  durationMs: number
  imageCount: number
  imageBytes: number
  usage?: TokenUsage
  finishReason?: string
  requestPayload: string
  responsePayload: string
  error?: string
}

export interface DiscoveredModel {
  id: string
  displayName: string
  version?: string
}

export interface TopologyNode {
  id: string
  kind: NodeKind
  label: string
  x: number
  y: number
  width: number
  height: number
}

export interface TopologyEdge {
  id: string
  sourceId: string | null
  targetId: string | null
  relation: EdgeRelation
  label: string
}

export interface TopologyPayload {
  nodes: TopologyNode[]
  edges: TopologyEdge[]
}

export interface DeltaPayload {
  createdIds: string[]
  modifiedIds: string[]
  redPenFocusedIds: string[]
}

export interface BoundsBox {
  x: number
  y: number
  width: number
  height: number
}

export interface ColorCluster {
  clusterId: string
  color: string
  semanticRole: string
  bounds: BoundsBox
  strokeCount: number
  overlapsNodeIds: string[]
  overlapsClusterIds: string[]
}

export interface ColorLayer {
  color: string
  semanticRole: string
  clusters: ColorCluster[]
}

export interface CanvasImagesPayload {
  fullImageDataUrl?: string
  focusCropDataUrl?: string
}

export interface IrService {
  name: string
  sourceRef?: string
  role?: string
}

export interface IrTable {
  name: string
  fields: string[]
}

export interface IrDatabase {
  name: string
  sourceRef?: string
  tables: IrTable[]
}

export interface IrAsyncComponent {
  name: string
  sourceRef?: string
  kind?: string
}

export interface IrRelation {
  from: string
  to: string
  kind: string
  detail?: string
}

export interface ArchitectureIr {
  summary: string
  services: IrService[]
  databases: IrDatabase[]
  asyncComponents: IrAsyncComponent[]
  relations: IrRelation[]
  focusedItems: string[]
}

export interface CanvasPatchOp {
  op:
    | 'update_label'
    | 'add_annotation'
    | 'create_node'
    | 'create_edge'
    | 'clear_canvas'
  shapeId?: string
  refId?: string
  kind?: NodeKind
  label: string
  x?: number
  y?: number
  width?: number
  height?: number
  sourceId?: string
  targetId?: string
  relation?: EdgeRelation
  color?: string
}

export type OutgoingWebMessage =
  | { type: 'CLIENT_READY' }
  | { type: 'GET_SETTINGS' }
  | { type: 'SAVE_SETTINGS'; settings: AppSettings }
  | { type: 'SET_MOCK_MODE'; mockMode: boolean }
  | { type: 'SET_DEBUG_LOGGING'; debugLogging: boolean }
  | { type: 'SET_UI_LANGUAGE'; uiLanguage: UiLanguage }
  | { type: 'RESET_SESSION' }
  | {
      type: 'FETCH_MODELS'
      target: 'llm' | 'gemini_asr'
      apiUrl: string
      apiKey: string
      preset?: LlmProviderPreset
    }
  | { type: 'PTT_START' }
  | { type: 'PTT_CANCEL' }
  | {
      type: 'PTT_COMMIT'
      mode: AppMode
      currentHtml?: string
      topology: TopologyPayload
      delta: DeltaPayload
      colorLayers: ColorLayer[]
      images?: CanvasImagesPayload
    }

export type BackendState =
  | 'idle'
  | 'recording'
  | 'transcribing'
  | 'reconstructing'
  | 'streaming'
  | 'error'

export type IncomingWebMessage =
  | {
      type: 'STATUS'
      state: BackendState
      message?: string
      mockMode: boolean
      platform: string
    }
  | {
      type: 'SETTINGS_SYNC'
      settings: AppSettings
      configFilePath: string
      logDirectory: string
    }
  | {
      type: 'DEBUG_TRACE'
      entry: DebugTraceEntry
    }
  | {
      type: 'MODELS_RESULT'
      target: 'llm' | 'gemini_asr'
      models: DiscoveredModel[]
      recommendedModel?: string
      error?: string
    }
  | {
      type: 'IR_UPDATED'
      ir: ArchitectureIr
    }
  | {
      type: 'ASR_RESULT'
      text: string
      audioBytes: number
      isMock: boolean
    }
  | {
      type: 'STREAM_CHUNK'
      chunk: string
      done: boolean
      mode?: AppMode
      truncated?: boolean
      finishReason?: string
    }
  | {
      type: 'CANVAS_PATCH'
      patches: CanvasPatchOp[]
    }
  | {
      type: 'ERROR'
      message: string
    }
