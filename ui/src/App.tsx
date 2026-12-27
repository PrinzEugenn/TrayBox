import { useCallback, useEffect, useRef, useState } from 'react'

import { isQuickMenuMode, sendToHost, subscribeHost } from '@/bridge/hostBridge'
import type {
  ExternalDragFrameMsg,
  MainStateSnapshot,
  QuickMenuStateMsg,
  ThemeChoice,
} from '@/bridge/types'
import { setGlassTempo } from '@/components/liquid-glass'
import { sweepFrom, sweepPage } from '@/components/liquid-glass/glass-sweep'
import { StatusUndoBar } from '@/components/StatusUndoBar'
import { TopBar } from '@/components/TopBar'
import { AppearanceView } from '@/views/AppearanceView'
import { BoxView } from '@/views/BoxView'
import { IconsView } from '@/views/IconsView'
import { QuickMenuView } from '@/views/QuickMenuView'
import { SettingsHubView } from '@/views/SettingsHubView'
import { TestMenuView } from '@/views/TestMenuView'

setGlassTempo('quick')

function setAttrIfChanged(el: HTMLElement, name: string, value: string) {
  if (el.getAttribute(name) !== value) el.setAttribute(name, value)
}

function applyDocumentTheme(dark: boolean, highContrast: boolean, languageTag: string, animationsEnabled: boolean) {
  const root = document.documentElement
  const nextLang = languageTag || 'zh-CN'
  if (root.lang !== nextLang) root.lang = nextLang
  if (root.classList.contains('dark') !== dark) root.classList.toggle('dark', dark)
  setAttrIfChanged(root, 'data-theme', dark ? 'dark' : 'light')
  setAttrIfChanged(root, 'data-high-contrast', highContrast ? 'true' : 'false')
  setAttrIfChanged(root, 'data-reduced-motion', animationsEnabled ? 'false' : 'true')
  const nextScheme = dark ? 'dark' : 'light'
  if (root.style.colorScheme !== nextScheme) root.style.colorScheme = nextScheme
}

export default function App() {
  const quickMode = isQuickMenuMode()
  const [snapshot, setSnapshot] = useState<MainStateSnapshot | null>(null)
  const [quickState, setQuickState] = useState<QuickMenuStateMsg | null>(null)
  const [dragFrame, setDragFrame] = useState<ExternalDragFrameMsg | null>(null)
  const [localStatus, setLocalStatus] = useState<string | null>(null)
  const lastRevRef = useRef(-1)
  const lastDarkRef = useRef<boolean | null>(null)
  const sweepAnchorRef = useRef<HTMLElement | null>(null)

  useEffect(() => {
    const unsubscribe = subscribeHost((msg) => {
      if (msg.type === 'state') {
        if (msg.rev < lastRevRef.current) return
        lastRevRef.current = msg.rev

        const nextDark = msg.appearance.resolvedDark
        const prevDark = lastDarkRef.current
        const anchor = sweepAnchorRef.current
        sweepAnchorRef.current = null

        const apply = () => {
          applyDocumentTheme(
            nextDark,
            msg.appearance.highContrast,
            msg.appearance.languageTag,
            msg.appearance.animationsEnabled,
          )
          setSnapshot(msg)
        }

        if (
          prevDark !== null &&
          prevDark !== nextDark &&
          anchor &&
          msg.appearance.animationsEnabled &&
          !msg.appearance.highContrast
        ) {
          lastDarkRef.current = nextDark
          const swept = sweepPage({
            ...sweepFrom(anchor, 'top'),
            work: Promise.resolve(),
            change: apply,
            tune: { gather: 140, hold: 60, run: 900, soft: 1.15, dusk: 0.08 },
          })
          if (!swept) apply()
        } else {
          lastDarkRef.current = nextDark
          apply()
        }
      } else if (msg.type === 'dragFrame') {
        setDragFrame(msg.active ? msg : null)
      } else if (msg.type === 'quickMenuState') {
        if (msg.rev < lastRevRef.current) return
        lastRevRef.current = msg.rev
        applyDocumentTheme(msg.dark, msg.highContrast, msg.languageTag, msg.animationsEnabled)
        setQuickState(msg)
      } else if (msg.type === 'testQuery') {
        let value = ''
        if (msg.query === 'tile-layout' && msg.arg) {
          value = window.__trayboxQueryTileLayout?.(msg.arg) ?? 'missing'
        } else if (msg.query === 'tile-name' && msg.arg) {
          const el = document.querySelector<HTMLElement>(`[data-item-key="${CSS.escape(msg.arg)}"]`)
          value = el?.getAttribute('aria-label') ?? ''
        }
        sendToHost({ type: 'testQueryResult', id: msg.id, value })
      }
    })

    sendToHost({ type: 'ready', mode: quickMode ? 'quick-menu' : 'main' })
    return unsubscribe
  }, [quickMode])

  // Forward top-level Escape key when no dialog/menu/input consumed it.
  useEffect(() => {
    if (quickMode) return
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented || e.repeat) return
      // Let native dialogs/popovers/menus handle Escape first when open.
      if (document.querySelector('[role="dialog"], [role="alertdialog"], [role="menu"]')) return
      sendToHost({ type: 'escapePressed' })
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [quickMode])

  const handleThemeSwitch = useCallback((_next: ThemeChoice, anchor: HTMLElement | null) => {
    sweepAnchorRef.current = anchor
  }, [])

  if (quickMode) {
    if (!quickState) return null
    return <QuickMenuView state={quickState} />
  }

  if (!snapshot) {
    return <div className="h-full w-full bg-transparent" />
  }

  const { appearance, view } = snapshot
  const effectiveStatus = localStatus ?? snapshot.status

  // Subtle ambient mesh behind clear glass controls so WebGL2 rim refraction stays visible
  // both over Windows 11 DesktopAcrylicBackdrop and over solid fallback mode.
  const surfaceStyle: React.CSSProperties = appearance.highContrast
    ? { background: 'Canvas', color: 'CanvasText' }
    : appearance.acrylic
      ? {
          background: appearance.resolvedDark
            ? 'radial-gradient(95% 70% at 18% 42%, rgba(96, 165, 250, 0.10), transparent 60%), radial-gradient(85% 75% at 88% 92%, rgba(167, 139, 250, 0.08), transparent 60%), rgba(22, 23, 28, 0.34)'
            : 'radial-gradient(95% 70% at 18% 42%, rgba(59, 130, 246, 0.09), transparent 60%), radial-gradient(85% 75% at 88% 92%, rgba(139, 92, 246, 0.07), transparent 60%), rgba(244, 246, 251, 0.28)',
        }
      : {
          background: appearance.resolvedDark
            ? 'radial-gradient(95% 70% at 18% 42%, rgba(56, 98, 168, 0.14), transparent 62%), radial-gradient(85% 75% at 88% 92%, rgba(98, 72, 164, 0.12), transparent 62%), #1c1d22'
            : 'radial-gradient(95% 70% at 18% 42%, rgba(147, 197, 253, 0.20), transparent 62%), radial-gradient(85% 75% at 88% 92%, rgba(196, 181, 253, 0.17), transparent 62%), #f3f5fa',
        }

  return (
    <div
      style={surfaceStyle}
      className="flex h-full w-full flex-col gap-3.5 overflow-hidden px-5 pt-3.5 pb-4 text-neutral-900 dark:text-neutral-100"
    >
      <TopBar snapshot={snapshot} />

      <main
        key={view}
        className={`flex min-h-0 flex-1 flex-col ${
          appearance.animationsEnabled && !appearance.highContrast ? 'traybox-view-enter' : ''
        }`}
      >
        {view === 'Box' && (
          <BoxView
            snapshot={snapshot}
            dragFrame={dragFrame}
            onLocalStatusChange={setLocalStatus}
          />
        )}
        {view === 'Manage' && (
          <div className="traybox-scroll -mx-4 -mt-2 min-h-0 flex-1 overflow-y-auto overflow-x-hidden px-4 pt-2 pb-4">
            <SettingsHubView snapshot={snapshot} />
          </div>
        )}
        {view === 'Appearance' && (
          <div className="traybox-scroll -mx-4 -mt-2 min-h-0 flex-1 overflow-y-auto overflow-x-hidden px-4 pt-2 pb-4">
            <AppearanceView snapshot={snapshot} onThemeSwitch={handleThemeSwitch} />
          </div>
        )}
        {view === 'Icons' && (
          <div className="traybox-scroll -mx-4 -mt-2 min-h-0 flex-1 overflow-y-auto overflow-x-hidden px-4 pt-2 pb-4">
            <IconsView snapshot={snapshot} />
          </div>
        )}
        {view === 'Menu' && !snapshot.isPublicBuild && (
          <div className="traybox-scroll -mx-4 -mt-2 min-h-0 flex-1 overflow-y-auto overflow-x-hidden px-4 pt-2 pb-4">
            <TestMenuView texts={snapshot.texts} />
          </div>
        )}
      </main>

      <StatusUndoBar
        status={effectiveStatus}
        canUndo={snapshot.canUndo}
        showBoxTools={view === 'Box'}
        organizing={snapshot.organizing}
        texts={snapshot.texts}
      />
    </div>
  )
}
