import { useEffect, useRef, useState } from 'react'
import { getTranslations } from '../i18n/translations'
import type {
  AppSettings,
  AsrLanguage,
  AsrProvider,
  DiscoveredModel,
  LlmProviderPreset,
  UiLanguage,
} from '../types/protocol'

export interface ModelDiscoveryState {
  models: DiscoveredModel[]
  recommendedModel?: string
  loading: boolean
  error?: string
  seq: number
}

interface SettingsModalProps {
  open: boolean
  settings: AppSettings
  configFilePath: string
  llmDiscovery: ModelDiscoveryState
  geminiAsrDiscovery: ModelDiscoveryState
  onFetchModels: (
    target: 'llm' | 'gemini_asr',
    apiUrl: string,
    apiKey: string,
    preset?: LlmProviderPreset,
  ) => void
  onClose: () => void
  onSave: (next: AppSettings) => void
}

const LLM_PRESETS: Record<
  LlmProviderPreset,
  { label?: string; apiUrl: string; model: string }
> = {
  'google-ai-studio': {
    label: 'Google AI Studio',
    apiUrl:
      'https://generativelanguage.googleapis.com/v1beta/openai/chat/completions',
    model: 'gemini-3.5-flash-lite',
  },
  openai: {
    label: 'OpenAI',
    apiUrl: 'https://api.openai.com/v1/chat/completions',
    model: 'gpt-4o-mini',
  },
  custom: {
    apiUrl: '',
    model: '',
  },
}

export function SettingsModal({
  open,
  settings,
  configFilePath,
  llmDiscovery,
  geminiAsrDiscovery,
  onFetchModels,
  onClose,
  onSave,
}: SettingsModalProps) {
  const [draft, setDraft] = useState<AppSettings>(settings)
  const [showWhisperKey, setShowWhisperKey] = useState(false)
  const [showGeminiKey, setShowGeminiKey] = useState(false)
  const [showLlmKey, setShowLlmKey] = useState(false)

  const lastLlmSeqRef = useRef(llmDiscovery.seq)
  const lastGeminiSeqRef = useRef(geminiAsrDiscovery.seq)
  const forceOldestLlmRef = useRef(false)
  const forceOldestGeminiRef = useRef(false)

  useEffect(() => {
    if (open) {
      setDraft(settings)
      lastLlmSeqRef.current = llmDiscovery.seq
      lastGeminiSeqRef.current = geminiAsrDiscovery.seq
      forceOldestLlmRef.current = false
      forceOldestGeminiRef.current = false

      if (settings.llmApiKey.trim()) {
        onFetchModels(
          'llm',
          settings.llmApiUrl,
          settings.llmApiKey,
          settings.llmProviderPreset,
        )
      }
      const gKey =
        settings.geminiApiKey.trim() ||
        (settings.llmProviderPreset === 'google-ai-studio'
          ? settings.llmApiKey.trim()
          : '')
      if (settings.asrProvider === 'gemini' && gKey) {
        onFetchModels('gemini_asr', settings.geminiApiBaseUrl, gKey)
      }
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open])

  // Apply oldest model when LLM discovery finishes
  useEffect(() => {
    if (llmDiscovery.seq === lastLlmSeqRef.current) return
    lastLlmSeqRef.current = llmDiscovery.seq
    if (!llmDiscovery.recommendedModel || llmDiscovery.models.length === 0) return

    setDraft((prev) => {
      const currentExists = llmDiscovery.models.some(
        (m) => m.id === prev.llmModel,
      )
      if (forceOldestLlmRef.current || !prev.llmModel || !currentExists) {
        forceOldestLlmRef.current = false
        return { ...prev, llmModel: llmDiscovery.recommendedModel! }
      }
      return prev
    })
  }, [llmDiscovery])

  // Apply oldest model when Gemini ASR discovery finishes
  useEffect(() => {
    if (geminiAsrDiscovery.seq === lastGeminiSeqRef.current) return
    lastGeminiSeqRef.current = geminiAsrDiscovery.seq
    if (
      !geminiAsrDiscovery.recommendedModel ||
      geminiAsrDiscovery.models.length === 0
    ) {
      return
    }

    setDraft((prev) => {
      const currentExists = geminiAsrDiscovery.models.some(
        (m) => m.id === prev.geminiAsrModel,
      )
      if (
        forceOldestGeminiRef.current ||
        !prev.geminiAsrModel ||
        !currentExists
      ) {
        forceOldestGeminiRef.current = false
        return { ...prev, geminiAsrModel: geminiAsrDiscovery.recommendedModel! }
      }
      return prev
    })
  }, [geminiAsrDiscovery])

  if (!open) return null

  const t = getTranslations(draft.uiLanguage)

  const applyLlmPreset = (preset: LlmProviderPreset) => {
    const info = LLM_PRESETS[preset]
    setDraft((prev) => ({
      ...prev,
      llmProviderPreset: preset,
      llmApiUrl: info.apiUrl || prev.llmApiUrl,
      llmModel: info.model || prev.llmModel,
      llmApiKey:
        preset === 'google-ai-studio' && !prev.llmApiKey && prev.geminiApiKey
          ? prev.geminiApiKey
          : prev.llmApiKey,
    }))
  }

  const handleAsrProviderChange = (provider: AsrProvider) => {
    setDraft((prev) => ({
      ...prev,
      asrProvider: provider,
      geminiApiKey:
        provider === 'gemini' &&
        !prev.geminiApiKey &&
        prev.llmProviderPreset === 'google-ai-studio' &&
        prev.llmApiKey
          ? prev.llmApiKey
          : prev.geminiApiKey,
    }))
  }

  const syncGoogleKeyAcrossBoth = () => {
    const key = draft.geminiApiKey || draft.llmApiKey
    if (!key) return
    const url = LLM_PRESETS['google-ai-studio'].apiUrl
    const fallbackModel = LLM_PRESETS['google-ai-studio'].model
    setDraft((prev) => ({
      ...prev,
      asrProvider: 'gemini',
      geminiApiKey: key,
      llmProviderPreset: 'google-ai-studio',
      llmApiUrl: url,
      llmModel: prev.llmModel || fallbackModel,
      llmApiKey: key,
    }))
    forceOldestLlmRef.current = true
    forceOldestGeminiRef.current = true
    onFetchModels('llm', url, key, 'google-ai-studio')
    onFetchModels('gemini_asr', draft.geminiApiBaseUrl, key)
  }

  return (
    <div
      className="modal-backdrop"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose()
      }}
    >
      <div
        className="settings-modal"
        role="dialog"
        aria-modal="true"
        aria-label={t.settings.dialogAria}
      >
        <div className="modal-header">
          <div>
            <h2>{t.settings.title}</h2>
            <p className="modal-subtitle">{t.settings.subtitle}</p>
          </div>
          <button
            type="button"
            className="icon-close-btn"
            onClick={onClose}
            title={t.settings.closeTitle}
          >
            ✕
          </button>
        </div>

        <div className="modal-body">
          <div className="settings-section">
            <div className="section-head">
              <span>{t.settings.runModeSection}</span>
              <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: '6px', fontWeight: 500 }}>
                  <span>{t.settings.uiLanguageLabel}:</span>
                  <select
                    className="select-input"
                    value={draft.uiLanguage}
                    onChange={(e) =>
                      setDraft((prev) => ({
                        ...prev,
                        uiLanguage: e.target.value as UiLanguage,
                      }))
                    }
                  >
                    <option value="en">English</option>
                    <option value="zh">简体中文</option>
                  </select>
                </label>
              </div>
            </div>
            <div className="pipeline-flags">
              <label className="mock-toggle">
                <input
                  type="checkbox"
                  checked={draft.mockMode}
                  onChange={(e) =>
                    setDraft((prev) => ({ ...prev, mockMode: e.target.checked }))
                  }
                />
                <span>{t.settings.mockModeCheck}</span>
              </label>
              <label className="mock-toggle">
                <input
                  type="checkbox"
                  checked={draft.sendCanvasImage}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      sendCanvasImage: e.target.checked,
                    }))
                  }
                />
                <span>{t.settings.sendImageCheck}</span>
              </label>
              <label className="mock-toggle">
                <input
                  type="checkbox"
                  checked={draft.enableTwoStageIr}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      enableTwoStageIr: e.target.checked,
                    }))
                  }
                />
                <span>{t.settings.twoStageIrCheck}</span>
              </label>
              <label className="mock-toggle">
                <input
                  type="checkbox"
                  checked={draft.enableDebugLogging}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      enableDebugLogging: e.target.checked,
                    }))
                  }
                />
                <span>{t.settings.debugModeCheck}</span>
              </label>
            </div>
          </div>

          <div className="settings-section">
            <div className="section-head">
              <span>{t.settings.asrSection}</span>
              <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                <select
                  className="select-input"
                  value={draft.asrLanguage}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      asrLanguage: e.target.value as AsrLanguage,
                    }))
                  }
                  title={t.settings.asrLangTitle}
                >
                  <option value="auto">{t.settings.asrLangAuto}</option>
                  <option value="zh-en">{t.settings.asrLangZhEn}</option>
                  <option value="zh">{t.settings.asrLangZh}</option>
                  <option value="en">{t.settings.asrLangEn}</option>
                  <option value="ja">{t.settings.asrLangJa}</option>
                </select>

                <select
                  className="select-input"
                  value={draft.asrProvider}
                  onChange={(e) =>
                    handleAsrProviderChange(e.target.value as AsrProvider)
                  }
                >
                  <option value="whisper">{t.settings.asrWhisperOption}</option>
                  <option value="gemini">{t.settings.asrGeminiOption}</option>
                </select>
              </div>
            </div>

            {draft.asrProvider === 'whisper' ? (
              <div className="form-grid">
                <label className="field">
                  <span>{t.settings.whisperUrl}</span>
                  <input
                    type="text"
                    value={draft.whisperApiUrl}
                    onChange={(e) =>
                      setDraft((prev) => ({
                        ...prev,
                        whisperApiUrl: e.target.value,
                      }))
                    }
                    placeholder="https://api.openai.com/v1/audio/transcriptions"
                  />
                </label>

                <label className="field">
                  <span>{t.settings.whisperModel}</span>
                  <input
                    type="text"
                    value={draft.whisperModel}
                    onChange={(e) =>
                      setDraft((prev) => ({
                        ...prev,
                        whisperModel: e.target.value,
                      }))
                    }
                    placeholder="whisper-1"
                  />
                </label>

                <label className="field field-full">
                  <span>{t.settings.whisperKey}</span>
                  <div className="key-row">
                    <input
                      type={showWhisperKey ? 'text' : 'password'}
                      value={draft.whisperApiKey}
                      onChange={(e) =>
                        setDraft((prev) => ({
                          ...prev,
                          whisperApiKey: e.target.value,
                        }))
                      }
                      placeholder="sk-..."
                    />
                    <button
                      type="button"
                      className="btn-secondary btn-sm"
                      onClick={() => setShowWhisperKey((v) => !v)}
                    >
                      {showWhisperKey ? t.settings.hide : t.settings.show}
                    </button>
                  </div>
                </label>
              </div>
            ) : (
              <div className="form-grid">
                <label className="field">
                  <span>{t.settings.geminiBaseUrl}</span>
                  <input
                    type="text"
                    value={draft.geminiApiBaseUrl}
                    onChange={(e) =>
                      setDraft((prev) => ({
                        ...prev,
                        geminiApiBaseUrl: e.target.value,
                      }))
                    }
                    placeholder="https://generativelanguage.googleapis.com/v1beta"
                  />
                </label>

                <div className="field">
                  <div className="field-label-row">
                    <span>{t.settings.geminiAsrModel}</span>
                    <button
                      type="button"
                      className="btn-link"
                      disabled={geminiAsrDiscovery.loading}
                      onClick={() => {
                        const key =
                          draft.geminiApiKey.trim() ||
                          (draft.llmProviderPreset === 'google-ai-studio'
                            ? draft.llmApiKey.trim()
                            : '')
                        forceOldestGeminiRef.current = true
                        onFetchModels(
                          'gemini_asr',
                          draft.geminiApiBaseUrl,
                          key,
                        )
                      }}
                    >
                      {geminiAsrDiscovery.loading
                        ? t.settings.fetching
                        : t.settings.fetchModels}
                    </button>
                  </div>

                  {geminiAsrDiscovery.models.length > 0 && (
                    <select
                      className="select-input"
                      value={
                        geminiAsrDiscovery.models.some(
                          (m) => m.id === draft.geminiAsrModel,
                        )
                          ? draft.geminiAsrModel
                          : ''
                      }
                      onChange={(e) => {
                        if (e.target.value) {
                          setDraft((prev) => ({
                            ...prev,
                            geminiAsrModel: e.target.value,
                          }))
                        }
                      }}
                    >
                      {!geminiAsrDiscovery.models.some(
                        (m) => m.id === draft.geminiAsrModel,
                      ) && (
                        <option value="">
                          {t.settings.selectFetchedModel}
                        </option>
                      )}
                      {geminiAsrDiscovery.models.map((m, idx) => (
                        <option key={m.id} value={m.id}>
                          {m.id}
                          {idx === 0 ? t.settings.oldestDefaultSuffix : ''}
                        </option>
                      ))}
                    </select>
                  )}

                  <input
                    type="text"
                    value={draft.geminiAsrModel}
                    onChange={(e) =>
                      setDraft((prev) => ({
                        ...prev,
                        geminiAsrModel: e.target.value,
                      }))
                    }
                    placeholder="gemini-3.5-flash-lite"
                  />
                  {geminiAsrDiscovery.error && (
                    <span className="field-error">
                      {geminiAsrDiscovery.error}
                    </span>
                  )}
                </div>

                <label className="field field-full">
                  <span>{t.settings.geminiKey}</span>
                  <div className="key-row">
                    <input
                      type={showGeminiKey ? 'text' : 'password'}
                      value={draft.geminiApiKey}
                      onChange={(e) =>
                        setDraft((prev) => ({
                          ...prev,
                          geminiApiKey: e.target.value,
                        }))
                      }
                      placeholder="AIza..."
                    />
                    <button
                      type="button"
                      className="btn-secondary btn-sm"
                      onClick={() => setShowGeminiKey((v) => !v)}
                    >
                      {showGeminiKey ? t.settings.hide : t.settings.show}
                    </button>
                  </div>
                </label>
              </div>
            )}
          </div>

          <div className="settings-section">
            <div className="section-head">
              <span>{t.settings.llmSection}</span>
              <div className="preset-tabs">
                {(
                  ['google-ai-studio', 'openai', 'custom'] as LlmProviderPreset[]
                ).map((preset) => (
                  <button
                    key={preset}
                    type="button"
                    className={`preset-tab ${
                      draft.llmProviderPreset === preset ? 'active' : ''
                    }`}
                    onClick={() => applyLlmPreset(preset)}
                  >
                    {preset === 'custom'
                      ? t.settings.presetCustomLabel
                      : LLM_PRESETS[preset].label}
                  </button>
                ))}
              </div>
            </div>

            <div className="form-grid">
              <label className="field">
                <span>{t.settings.llmUrl}</span>
                <input
                  type="text"
                  value={draft.llmApiUrl}
                  onChange={(e) =>
                    setDraft((prev) => ({ ...prev, llmApiUrl: e.target.value }))
                  }
                  placeholder="https://api.openai.com/v1/chat/completions"
                />
              </label>

              <div className="field">
                <div className="field-label-row">
                  <span>{t.settings.llmModel}</span>
                  <button
                    type="button"
                    className="btn-link"
                    disabled={llmDiscovery.loading}
                    onClick={() => {
                      forceOldestLlmRef.current = true
                      onFetchModels(
                        'llm',
                        draft.llmApiUrl,
                        draft.llmApiKey,
                        draft.llmProviderPreset,
                      )
                    }}
                  >
                    {llmDiscovery.loading
                      ? t.settings.fetching
                      : t.settings.fetchModelsOldest}
                  </button>
                </div>

                {llmDiscovery.models.length > 0 && (
                  <select
                    className="select-input"
                    value={
                      llmDiscovery.models.some((m) => m.id === draft.llmModel)
                        ? draft.llmModel
                        : ''
                    }
                    onChange={(e) => {
                      if (e.target.value) {
                        setDraft((prev) => ({
                          ...prev,
                          llmModel: e.target.value,
                        }))
                      }
                    }}
                  >
                    {!llmDiscovery.models.some(
                      (m) => m.id === draft.llmModel,
                    ) && (
                      <option value="">{t.settings.selectFetchedModel}</option>
                    )}
                    {llmDiscovery.models.map((m, idx) => (
                      <option key={m.id} value={m.id}>
                        {m.id}
                        {idx === 0 ? t.settings.oldestDefaultSuffix : ''}
                      </option>
                    ))}
                  </select>
                )}

                <input
                  type="text"
                  value={draft.llmModel}
                  onChange={(e) =>
                    setDraft((prev) => ({ ...prev, llmModel: e.target.value }))
                  }
                  placeholder="gemini-3.5-flash-lite / gpt-4o-mini"
                />
                {llmDiscovery.error && (
                  <span className="field-error">{llmDiscovery.error}</span>
                )}
              </div>

              <label className="field field-full">
                <span>{t.settings.llmKey}</span>
                <div className="key-row">
                  <input
                    type={showLlmKey ? 'text' : 'password'}
                    value={draft.llmApiKey}
                    onChange={(e) =>
                      setDraft((prev) => ({
                        ...prev,
                        llmApiKey: e.target.value,
                      }))
                    }
                    placeholder="AIza... / sk-..."
                  />
                  <button
                    type="button"
                    className="btn-secondary btn-sm"
                    onClick={() => setShowLlmKey((v) => !v)}
                  >
                    {showLlmKey ? t.settings.hide : t.settings.show}
                  </button>
                </div>
              </label>
            </div>

            {(draft.geminiApiKey || draft.llmApiKey) && (
              <div style={{ marginTop: '8px' }}>
                <button
                  type="button"
                  className="btn-link"
                  onClick={syncGoogleKeyAcrossBoth}
                >
                  {t.settings.syncGoogleKey}
                </button>
              </div>
            )}
          </div>

          <div className="config-path-box">
            <span>{t.settings.localConfigPath} </span>
            <code>{configFilePath || 'AppData/DrawToAi/settings.json'}</code>
          </div>
        </div>

        <div className="modal-footer">
          <button type="button" className="btn-secondary" onClick={onClose}>
            {t.settings.cancel}
          </button>
          <button
            type="button"
            className="btn-primary"
            onClick={() => {
              onSave(draft)
              onClose()
            }}
          >
            {t.settings.save}
          </button>
        </div>
      </div>
    </div>
  )
}
