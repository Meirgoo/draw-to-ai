import type { IncomingWebMessage, OutgoingWebMessage } from '../types/protocol'

interface PhotinoExternal {
  sendMessage?: (message: string) => void
  receiveMessage?: (callback: (message: string) => void) => void
}

function getExternal(): PhotinoExternal | undefined {
  return (window as unknown as { external?: PhotinoExternal }).external
}

export function isPhotinoHost(): boolean {
  const ext = getExternal()
  return typeof ext?.sendMessage === 'function' && typeof ext?.receiveMessage === 'function'
}

export function sendToBackend(payload: OutgoingWebMessage): boolean {
  const ext = getExternal()
  if (typeof ext?.sendMessage === 'function') {
    ext.sendMessage(JSON.stringify(payload))
    return true
  }

  console.debug('[PhotinoBridge:dev-fallback] ->', payload)
  return false
}

export function subscribeBackendMessages(
  onMessage: (message: IncomingWebMessage) => void,
): () => void {
  const ext = getExternal()
  let active = true

  if (typeof ext?.receiveMessage === 'function') {
    ext.receiveMessage((raw: string) => {
      if (!active) return
      try {
        const parsed = JSON.parse(raw) as IncomingWebMessage
        onMessage(parsed)
      } catch (err) {
        console.error('[PhotinoBridge] Failed to parse backend message:', err, raw)
      }
    })
  }

  return () => {
    active = false
  }
}
