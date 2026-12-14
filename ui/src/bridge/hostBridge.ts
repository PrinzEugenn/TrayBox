import type { HostToUiMessage, UiToHostMessage } from './types';

interface WebView2Host {
  postMessage(message: unknown): void;
  addEventListener(type: 'message', listener: (ev: { data: unknown }) => void): void;
  removeEventListener(type: 'message', listener: (ev: { data: unknown }) => void): void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2Host;
    };
  }
}

type Listener = (msg: HostToUiMessage) => void;

const listeners = new Set<Listener>();
const iconCache = new Map<string, { v: number; url: string }>();
let initialized = false;

function handleRawMessage(raw: unknown) {
  let msg: HostToUiMessage | null = null;
  if (typeof raw === 'string') {
    try {
      msg = JSON.parse(raw) as HostToUiMessage;
    } catch {
      return;
    }
  } else if (raw && typeof raw === 'object') {
    msg = raw as HostToUiMessage;
  }
  if (!msg || typeof msg !== 'object' || !('type' in msg)) return;

  if (msg.type === 'state' && msg.iconUpdates) {
    for (const [key, entry] of Object.entries(msg.iconUpdates)) {
      const existing = iconCache.get(key);
      if (!existing || entry.v >= existing.v) {
        iconCache.set(key, entry);
      }
    }
  }

  for (const listener of listeners) {
    listener(msg);
  }
}

function ensureBound() {
  if (initialized) return;
  initialized = true;
  const webview = window.chrome?.webview;
  if (webview) {
    webview.addEventListener('message', (ev) => handleRawMessage(ev.data));
  }
  // Allow standalone browser debugging via window.postMessage
  window.addEventListener('message', (ev) => {
    if (ev.source === window && ev.data && typeof ev.data === 'object' && '__trayboxHost' in ev.data) {
      handleRawMessage((ev.data as { payload: unknown }).payload);
    }
  });
}

export function subscribeHost(listener: Listener): () => void {
  ensureBound();
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

export function sendToHost(message: UiToHostMessage): void {
  const webview = window.chrome?.webview;
  if (webview) {
    webview.postMessage(message);
  }
}

export function getCachedIconUrl(key: string): string | undefined {
  return iconCache.get(key)?.url;
}

export function isQuickMenuMode(): boolean {
  return window.location.hash === '#quick-menu' || new URLSearchParams(window.location.search).get('mode') === 'quick-menu';
}
