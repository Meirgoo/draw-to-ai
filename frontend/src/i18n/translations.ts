import type { UiLanguage } from '../types/protocol'

export interface Translations {
  toolbar: {
    select: string
    selectTitle: string
    service: string
    serviceTitle: string
    storage: string
    storageTitle: string
    arrowTitle: string
    redPen: string
    redPenTitle: string
    blackPen: string
    blackPenTitle: string
    bluePen: string
    bluePenTitle: string
    greenPen: string
    greenPenTitle: string
    eraser: string
    eraserTitle: string
    text: string
    textTitle: string
    clearCanvas: string
    clearCanvasTitle: string
  }
  hud: {
    recording: string
    idleLive: string
    idleArch: string
    redFocusCount: (count: number) => string
  }
  panel: {
    modeAriaLabel: string
    modeArch: string
    modeLive: string
    titleArch: string
    titleLive: string
    settingsBtn: string
    settingsBtnTitle: string
    langSwitchTitle: string
    browserPreview: string
    photinoHost: string
    customLlm: string
    debugLabel: string
    debugTitle: string
    mockLabel: string
    mockTitle: string
    resetIr: string
    resetIrTitle: string
    clear: string
    clearLive: string
    clearLiveTitle: string
    tabResponse: string
    tabPreview: string
    tabDebug: (count: number) => string
    errorPrefix: string
    lastPttDelta: string
    deltaCreated: string
    deltaModified: string
    deltaRedFocused: string
    speechTranscript: string
    transcriptPlaceholder: string
    reconstructedIr: string
    irServices: string
    irDatabases: string
    irAsyncExt: string
    irRelations: string
    streamingResponse: string
    streamingPlaceholder: string
    appliedPatches: string
    clearedCanvasOp: string
    restartIframe: string
    restartIframeTitle: string
    copyHtml: string
    copiedHtml: string
    copyHtmlTitle: string
    viewHtml: string
    backToPreview: string
    viewHtmlTitle: string
    generatingChars: (chars: number) => string
    instructionLabel: string
    noHtmlYet: string
    liveEmptyTitle: string
    liveEmptyDesc1Prefix: string
    liveEmptyDesc1Suffix: string
    liveEmptyDesc2: string
    livePreviewTitle: string
    tokenSummary: string
    clearLogs: string
    localLogDir: string
    noTracesYet: string
    debugDisabledHint: string
    requestLabel: (chars: number) => string
    responseLabel: (chars: number) => string
  }
  settings: {
    dialogAria: string
    title: string
    subtitle: string
    closeTitle: string
    runModeSection: string
    uiLanguageLabel: string
    mockModeCheck: string
    sendImageCheck: string
    twoStageIrCheck: string
    debugModeCheck: string
    asrSection: string
    asrLangTitle: string
    asrLangAuto: string
    asrLangZhEn: string
    asrLangZh: string
    asrLangEn: string
    asrLangJa: string
    asrWhisperOption: string
    asrGeminiOption: string
    whisperUrl: string
    whisperModel: string
    whisperKey: string
    geminiBaseUrl: string
    geminiAsrModel: string
    geminiKey: string
    show: string
    hide: string
    fetchModels: string
    fetchModelsOldest: string
    fetching: string
    selectFetchedModel: string
    oldestDefaultSuffix: string
    llmSection: string
    presetCustomLabel: string
    llmUrl: string
    llmModel: string
    llmKey: string
    syncGoogleKey: string
    localConfigPath: string
    cancel: string
    save: string
  }
  errors: {
    liveTruncated: (reason?: string) => string
    liveMissingHtml: string
  }
}

const EN: Translations = {
  toolbar: {
    select: 'Select',
    selectTitle: 'Select / Edit Labels (V)',
    service: 'Service',
    serviceTitle: 'Black Box: Service (1)',
    storage: 'Storage',
    storageTitle: 'Blue Box: Storage (2)',
    arrowTitle: 'Arrow sync/async (Press 3 again to toggle solid/dashed)',
    redPen: 'Red Pen',
    redPenTitle: 'Red Pen: Circle / Annotate (4)',
    blackPen: 'Black Pen',
    blackPenTitle: 'Black Pen: Hand-drawn Service / Logic / Sketch (5)',
    bluePen: 'Blue Pen',
    bluePenTitle: 'Blue Pen: Hand-drawn DB / Schema / Water (6)',
    greenPen: 'Green Pen',
    greenPenTitle: 'Green Pen: Hand-drawn Async / Terrain / Props (7)',
    eraser: 'Eraser',
    eraserTitle: 'Eraser (E)',
    text: 'Text',
    textTitle: 'Text Label (T)',
    clearCanvas: 'Clear',
    clearCanvasTitle: 'Clear canvas drawings',
  },
  hud: {
    recording: 'Recording... Release Space to submit | Press Esc to cancel',
    idleLive:
      'Focus canvas & hold Space to speak/generate (Space inside right preview stays in-game)',
    idleArch:
      'Hold Space on canvas to speak & draw (Black/Blue/Green ink + Red pen focus)',
    redFocusCount: (count) => `Red focus: ${count}`,
  },
  panel: {
    modeAriaLabel: 'Workspace Mode',
    modeArch: 'Architecture (arch)',
    modeLive: 'Live Preview (live)',
    titleArch: 'Architecture Copilot',
    titleLive: 'Live Doodle Studio',
    settingsBtn: '⚙ Settings',
    settingsBtnTitle: 'Open model & local configuration settings',
    langSwitchTitle: 'Switch UI Language (English / 中文)',
    browserPreview: 'Browser Preview (No Photino)',
    photinoHost: 'Photino Host',
    customLlm: 'Custom LLM',
    debugLabel: 'Debug',
    debugTitle: 'Record API requests, responses, and token usage',
    mockLabel: 'Mock',
    mockTitle: 'Toggle Mock Whisper/LLM pipeline',
    resetIr: 'Reset IR',
    resetIrTitle: 'Clear server-side reconstructed Architecture IR memory',
    clear: 'Clear',
    clearLive: 'Reset Live',
    clearLiveTitle: 'Clear current prototype HTML and start fresh',
    tabResponse: 'Response',
    tabPreview: 'Live Preview',
    tabDebug: (count) => `Debug Logs (${count})`,
    errorPrefix: 'Error:',
    lastPttDelta: 'Last PTT Delta',
    deltaCreated: 'created',
    deltaModified: 'modified',
    deltaRedFocused: 'redPenFocused',
    speechTranscript: 'Speech Transcript',
    transcriptPlaceholder:
      'Click the canvas on the left and hold Space to speak/submit (supports colored ink + shapes).',
    reconstructedIr: 'Reconstructed Architecture IR',
    irServices: 'Services',
    irDatabases: 'Databases',
    irAsyncExt: 'Async / Ext',
    irRelations: 'Relations',
    streamingResponse: 'Streaming Response',
    streamingPlaceholder: 'Waiting for voice or canvas submission...',
    appliedPatches: 'Applied Canvas Patches',
    clearedCanvasOp: 'Cleared canvas',
    restartIframe: '↻ Restart',
    restartIframeTitle: 'Force reload current iframe',
    copyHtml: '📋 Copy HTML',
    copiedHtml: '✓ Copied',
    copyHtmlTitle: 'Copy complete single-file HTML',
    viewHtml: '</> View HTML',
    backToPreview: '▶ Preview',
    viewHtmlTitle: 'View generated HTML source',
    generatingChars: (chars) => `Generating... ${chars} chars`,
    instructionLabel: 'Prompt:',
    noHtmlYet: 'No HTML generated yet',
    liveEmptyTitle: 'Doodle to Prototype · Live Preview',
    liveEmptyDesc1Prefix:
      'Sketch freely on the left canvas (characters, terrain, UI, red-pen highlights, or handwritten notes), click the canvas, then hold ',
    liveEmptyDesc1Suffix: ' to speak and release to generate.',
    liveEmptyDesc2:
      'AI builds a self-contained interactive prototype with synthesized Web Audio SFX and particles right here. Spacebar presses inside the preview stay inside the game.',
    livePreviewTitle: 'Live Prototype Preview',
    tokenSummary: 'Token Usage Summary',
    clearLogs: 'Clear Logs',
    localLogDir: 'Local log directory:',
    noTracesYet:
      'No traces recorded yet. Hold Space and submit once to inspect exact payloads, responses, and token usage.',
    debugDisabledHint:
      'Debug logging is disabled. Enable "Debug" above to record requests and responses.',
    requestLabel: (chars) => `Request (${chars} chars)`,
    responseLabel: (chars) => `Response (${chars} chars)`,
  },
  settings: {
    dialogAria: 'Model and Local Configuration Settings',
    title: 'Model & ASR Settings',
    subtitle: 'Saved to local config file and loaded automatically on startup',
    closeTitle: 'Close',
    runModeSection: 'Run Mode & Sketch Understanding',
    uiLanguageLabel: 'UI Language',
    mockModeCheck: 'Mock Mode (Local simulation without API keys)',
    sendImageCheck:
      'Send Canvas Multimodal Snapshot (reads hand-drawn DBs/fields/handwriting)',
    twoStageIrCheck:
      'Enable Two-Stage Server IR Reconstruction (structure before analysis)',
    debugModeCheck:
      'Enable Debug Mode (record request/response logs & token usage)',
    asrSection: 'Speech-to-Text (ASR)',
    asrLangTitle: 'Speech Recognition Language',
    asrLangAuto: 'Language: Auto-detect',
    asrLangZhEn: 'Language: Chinese + English Terms',
    asrLangZh: 'Language: Simplified Chinese (zh)',
    asrLangEn: 'Language: English (en)',
    asrLangJa: 'Language: Japanese (ja)',
    asrWhisperOption: 'Whisper (OpenAI / Groq / Compatible)',
    asrGeminiOption: 'Google AI Studio (Gemini Native Audio)',
    whisperUrl: 'Whisper API URL',
    whisperModel: 'Whisper Model',
    whisperKey: 'Whisper API Key',
    geminiBaseUrl: 'Gemini API Base URL',
    geminiAsrModel: 'Gemini ASR Model',
    geminiKey: 'Google AI Studio API Key',
    show: 'Show',
    hide: 'Hide',
    fetchModels: 'Fetch Models',
    fetchModelsOldest: 'Fetch Models (Oldest Default)',
    fetching: 'Fetching...',
    selectFetchedModel: '-- Select fetched model --',
    oldestDefaultSuffix: ' (oldest default)',
    llmSection: 'LLM Streaming / Generation',
    presetCustomLabel: 'Custom / Compatible',
    llmUrl: 'LLM API URL',
    llmModel: 'LLM Model',
    llmKey: 'LLM API Key',
    syncGoogleKey:
      'Use this key for both Google AI Studio ASR & LLM (and fetch oldest model)',
    localConfigPath: 'Local config file:',
    cancel: 'Cancel',
    save: 'Save & Persist',
  },
  errors: {
    liveTruncated: (reason) =>
      `Generated output was truncated (finish_reason: ${reason ?? 'incomplete_html'}); kept the previous working view instead of injecting broken HTML.`,
    liveMissingHtml:
      'No complete ```html ... ``` code block was found in the response. Inspect "View HTML" or "Debug Logs" for details.',
  },
}

const ZH: Translations = {
  toolbar: {
    select: '选择',
    selectTitle: '选择 / 编辑标签 (V)',
    service: 'Service',
    serviceTitle: '黑框 Service (1)',
    storage: 'Storage',
    storageTitle: '蓝框 Storage (2)',
    arrowTitle: '箭头 sync/async (再按 3 切换实线/虚线)',
    redPen: '红笔',
    redPenTitle: '红笔圈选/批注 (4)',
    blackPen: '黑笔',
    blackPenTitle: '黑笔：手绘服务/线条/草图 (5)',
    bluePen: '蓝笔',
    bluePenTitle: '蓝笔：手绘库表/水体/装饰 (6)',
    greenPen: '绿笔',
    greenPenTitle: '绿笔：手绘异步/地形/道具 (7)',
    eraser: '橡皮',
    eraserTitle: '橡皮擦 (E)',
    text: '文字',
    textTitle: '文字标识 (T)',
    clearCanvas: '清空',
    clearCanvasTitle: '清空画布涂鸦',
  },
  hud: {
    recording: '录音中... 松开 Space 提交 | 按 Esc 取消本次记录',
    idleLive: '画布聚焦时按住 Space 说话生成/魔改原型（右侧游玩时空格不触发录音）',
    idleArch: '按住 Space 提交（支持黑/蓝/绿彩色手绘 + 红笔聚焦）',
    redFocusCount: (count) => `红笔聚焦: ${count}`,
  },
  panel: {
    modeAriaLabel: '工作模式',
    modeArch: '架构模式 (arch)',
    modeLive: '所见即所得 (live)',
    titleArch: 'Architecture Copilot',
    titleLive: 'Live Doodle Studio',
    settingsBtn: '⚙ 设置',
    settingsBtnTitle: '打开模型与本地配置设置',
    langSwitchTitle: '切换界面语言 (English / 中文)',
    browserPreview: '浏览器预览 (无 Photino)',
    photinoHost: 'Photino 宿主',
    customLlm: '自定义模型',
    debugLabel: '调试',
    debugTitle: '记录发送给 API 的内容、返回结果与 Token 消耗',
    mockLabel: 'Mock',
    mockTitle: '切换 Mock 仿真管线',
    resetIr: '重置IR',
    resetIrTitle: '清空服务端已重构的架构 IR 记忆',
    clear: 'Clear',
    clearLive: '清空原型',
    clearLiveTitle: '清空当前原型并从头开始',
    tabResponse: '分析输出',
    tabPreview: '实时预览',
    tabDebug: (count) => `调试日志 (${count})`,
    errorPrefix: '错误：',
    lastPttDelta: '本次提交增量',
    deltaCreated: '新增',
    deltaModified: '修改',
    deltaRedFocused: '红笔聚焦',
    speechTranscript: '语音转写',
    transcriptPlaceholder:
      '点击左侧画布后按住 Space 说话/提交（支持彩色手绘 + 框线）。',
    reconstructedIr: '重构架构 IR',
    irServices: 'Services',
    irDatabases: 'Databases',
    irAsyncExt: 'Async / Ext',
    irRelations: 'Relations',
    streamingResponse: '流式响应',
    streamingPlaceholder: '等待语音提交或画布增量分析...',
    appliedPatches: '已应用画布补丁',
    clearedCanvasOp: '已清空画布',
    restartIframe: '↻ 重开',
    restartIframeTitle: '强制重载当前 iframe',
    copyHtml: '📋 复制 HTML',
    copiedHtml: '✓ 已复制',
    copyHtmlTitle: '复制完整单文件 HTML',
    viewHtml: '</> 查看 HTML',
    backToPreview: '▶ 返回预览',
    viewHtmlTitle: '查看当前 HTML 代码或流式输出',
    generatingChars: (chars) => `生成中... ${chars} chars`,
    instructionLabel: '指令：',
    noHtmlYet: '暂无 HTML 代码',
    liveEmptyTitle: '涂鸦即原型 · 所见即所得',
    liveEmptyDesc1Prefix:
      '在左侧用画笔随便涂鸦（人物、地形、机关、UI 草图，用红笔圈出重点或写几句玩法提示），点击左侧画布后按住 ',
    liveEmptyDesc1Suffix: ' 说出想法并松开。',
    liveEmptyDesc2:
      'AI 会直接生成带音效、粒子和手绘质感的单文件交互作品，在这里实时运行；点击右侧画面游玩时，空格键不会触发录音。',
    livePreviewTitle: '实时原型预览',
    tokenSummary: 'Token 消耗汇总',
    clearLogs: '清空日志',
    localLogDir: '本地落盘目录：',
    noTracesYet:
      '暂无请求记录。按住 Space 提交一次操作后，这里会展示每一阶段的真实发送/接收内容与 Token 消耗。',
    debugDisabledHint: '调试模式已关闭，请勾选上方“调试”以记录请求和回复。',
    requestLabel: (chars) => `发送内容 (Request · ${chars} chars)`,
    responseLabel: (chars) => `返回内容 (Response · ${chars} chars)`,
  },
  settings: {
    dialogAria: '模型与本地配置设置',
    title: '模型与音频转写设置',
    subtitle: '保存后会固化到本地配置文件，下次启动自动加载',
    closeTitle: '关闭',
    runModeSection: '运行模式与草图理解',
    uiLanguageLabel: '界面语言',
    mockModeCheck: 'Mock Mode（无 Key 本地仿真）',
    sendImageCheck: '发送画布多模态截图（识别手绘数据库/字段/手写标识）',
    twoStageIrCheck: '启用服务端两阶段 IR 重构（先结构化再分析）',
    debugModeCheck: '启用调试模式（记录请求/响应日志与 Token 统计）',
    asrSection: '语音转写服务（ASR）',
    asrLangTitle: '语音识别语言',
    asrLangAuto: '语言：自动识别',
    asrLangZhEn: '语言：简体中文 + 英文术语',
    asrLangZh: '语言：简体中文 (zh)',
    asrLangEn: '语言：English (en)',
    asrLangJa: '语言：日本語 (ja)',
    asrWhisperOption: 'Whisper（OpenAI / Groq / 本地兼容）',
    asrGeminiOption: 'Google AI Studio（Gemini 原生音频）',
    whisperUrl: 'Whisper API URL',
    whisperModel: 'Whisper Model',
    whisperKey: 'Whisper API Key',
    geminiBaseUrl: 'Gemini API Base URL',
    geminiAsrModel: 'Gemini ASR Model',
    geminiKey: 'Google AI Studio API Key',
    show: '显示',
    hide: '隐藏',
    fetchModels: '获取可用模型',
    fetchModelsOldest: '获取可用模型(默认选最老)',
    fetching: '获取中...',
    selectFetchedModel: '-- 选择已获取模型 --',
    oldestDefaultSuffix: ' (最老默认)',
    llmSection: '流式推理模型（LLM）',
    presetCustomLabel: 'Custom / 兼容端点',
    llmUrl: 'LLM API URL',
    llmModel: 'LLM Model',
    llmKey: 'LLM API Key',
    syncGoogleKey: '一键将该 Key 同时用于 Google AI Studio ASR 与 LLM（并拉取最老可用模型）',
    localConfigPath: '本地配置文件：',
    cancel: '取消',
    save: '保存并固化到本地',
  },
  errors: {
    liveTruncated: (reason) =>
      `生成代码被截断（finish_reason: ${reason ?? 'incomplete_html'}），已保留上一版可运行画面，未注入损坏代码。`,
    liveMissingHtml:
      '未在模型回复中检测到完整的 ```html ... ``` 代码块，可点击「查看 HTML」或「调试日志」检查。',
  },
}

const STATUS_ZH_MAP: Record<string, string> = {
  'Initializing...': '正在初始化...',
  'Connected to Photino host': '已连接到 Photino 宿主',
  'Recording audio...': '正在录音...',
  'Transcribing speech...': '正在转写语音...',
  'No audio captured; sending canvas context...': '未捕获语音，仅提交画布上下文...',
  'Reconstructing sketch & color layers into Architecture IR...': '正在重构草图与颜色分层为架构 IR...',
  'Streaming architecture response...': '正在流式生成架构分析...',
  'Generating live interactive prototype...': '正在生成实时交互原型...',
  'Live prototype updated': '实时原型已更新',
  Done: '完成',
  Cancelled: '已取消',
  'Recording cancelled (Esc)': '录音已取消 (Esc)',
  'Architecture IR memory cleared': '架构 IR 记忆已清空',
  'Mock Mode enabled': '已开启 Mock 模式',
  'Live API Mode enabled': '已开启真实 API 模式',
  'Debug logging enabled': '已开启调试日志',
  'Debug logging disabled': '已关闭调试日志',
  'Settings saved (Mock Mode)': '设置已保存（Mock 模式）',
  'Settings saved (Live API Mode)': '设置已保存（真实 API 模式）',
}

export function getTranslations(lang: UiLanguage): Translations {
  return lang === 'zh' ? ZH : EN
}

export function localizeStatusMessage(message: string, lang: UiLanguage): string {
  if (lang !== 'zh') return message
  return STATUS_ZH_MAP[message] ?? message
}
