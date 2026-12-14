import { Home, Power, RefreshCw, Settings, type LucideIcon } from 'lucide-react'
import { useEffect, useLayoutEffect, useRef } from 'react'

import { sendToHost } from '@/bridge/hostBridge'
import type { QuickMenuStateMsg } from '@/bridge/types'

type QuickMenuAction = 'open' | 'settings' | 'refresh' | 'exit'

interface MenuEntry {
  action: QuickMenuAction
  label: string
  Icon: LucideIcon
  destructive?: boolean
}

// Keep in exact sync with QuickMenu.cs HaloX / HaloTop / HaloBottom so the rounded-3xl card
// aligns pixel-for-pixel with the host window's 24px acrylic mask and transparent shadow halo.
const HALO_X = 24
const HALO_TOP = 16
const HALO_BOTTOM = 30

const CARD_ENTER_DURATION = 130
const LIST_ENTER_DURATION = 160
const ENTER_EASING = 'cubic-bezier(0.23, 1, 0.32, 1)'

/**
 * Tray icon context menu strictly following the official Liquid Glass `GlassMenu` / `GlassCard`
 * (`SURFACE_CARD`) specification:
 * - Surface: `rounded-3xl` (24px), `p-1.5` (6px), `min-w-44` (`208px..280px`), `text-[15px]`
 * - Rows: `h-10` (40px), `rounded-2xl` (16px concentric), `px-3.5`, `gap-2.5`, `font-medium`,
 *   `hover:bg-current/10`, `[&_svg]:size-4`
 * - Separator: `mx-3.5 my-1 h-px shrink-0 bg-current/15`
 * - Destructive item: `text-red-600 dark:text-red-400`
 * - Optics: translucent frosted glass (`SURFACE_CARD` 60% tint over native 24px-masked Desktop
 *   Acrylic, or 86% frosted fallback), directional Liquid Glass specular bezel rim (`uBezelShine`),
 *   soft elevation drop shadow in the transparent halo, and zero hover swell (`swell={false}`).
 */
export function QuickMenuView({ state }: { state: QuickMenuStateMsg }) {
  const cardRef = useRef<HTMLDivElement>(null)
  const listRef = useRef<HTMLDivElement>(null)
  const openSeqRef = useRef<number | null>(null)
  const lastMeasuredRef = useRef('')

  useEffect(() => {
    const list = listRef.current
    if (!list) return

    const report = () => {
      // p-1.5 adds 6px on each side (12px total) around the list.
      const cardWidth = Math.min(280, Math.max(208, Math.ceil(list.scrollWidth) + 12))
      const cardHeight = Math.ceil(list.offsetHeight) + 12
      if (cardWidth < 1 || cardHeight < 1) return
      const width = cardWidth + HALO_X * 2
      const height = cardHeight + HALO_TOP + HALO_BOTTOM
      const size = `${width}x${height}`
      if (size === lastMeasuredRef.current) return
      lastMeasuredRef.current = size
      sendToHost({ type: 'quickMenuMeasure', width, height })
    }

    report()
    const observer = new ResizeObserver(report)
    observer.observe(list)
    return () => observer.disconnect()
  }, [
    state.languageTag,
    state.texts.openTrayBox,
    state.texts.settings,
    state.texts.refreshTrayIcons,
    state.texts.exitAndRestore,
  ])

  // Subtle Liquid Glass entrance without ever moving or scaling the 24px glass boundary away from
  // the host's masked Desktop Acrylic layer.
  useLayoutEffect(() => {
    const previous = openSeqRef.current
    openSeqRef.current = state.openSeq
    if (state.openSeq <= 0) return
    if (previous !== null && state.openSeq <= previous) return
    if (!state.animationsEnabled || state.highContrast) return

    cardRef.current?.animate([{ opacity: 0 }, { opacity: 1 }], {
      duration: CARD_ENTER_DURATION,
      easing: ENTER_EASING,
    })
    listRef.current?.animate(
      [
        { opacity: 0, transform: 'translateY(4px)' },
        { opacity: 1, transform: 'translateY(0)' },
      ],
      { duration: LIST_ENTER_DURATION, easing: ENTER_EASING },
    )
  }, [state.openSeq, state.animationsEnabled, state.highContrast])

  // Keyboard navigation: ArrowUp/ArrowDown cycle items, Enter/Space activate, Escape closes.
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      const menu = cardRef.current
      if (!menu) return

      if (event.key === 'Escape') {
        event.preventDefault()
        event.stopPropagation()
        sendToHost({ type: 'quickMenuClose' })
        return
      }

      const items = Array.from(menu.querySelectorAll<HTMLButtonElement>('[data-quick-menu-item]'))
      if (items.length === 0) return

      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault()
        const current = items.indexOf(document.activeElement as HTMLButtonElement)
        const step = event.key === 'ArrowDown' ? 1 : -1
        const next =
          current === -1
            ? step === 1
              ? 0
              : items.length - 1
            : (current + step + items.length) % items.length
        items[next]?.focus()
        return
      }

      if (event.key === 'Enter' || event.key === ' ' || event.key === 'Spacebar') {
        const focused =
          document.activeElement instanceof HTMLElement
            ? document.activeElement.closest<HTMLButtonElement>('[data-quick-menu-item]')
            : null
        const button = focused ?? items[0]
        if (!button) return
        event.preventDefault()
        button.click()
      }
    }

    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [])

  const entries: MenuEntry[] = [
    { action: 'open', label: state.texts.openTrayBox, Icon: Home },
    { action: 'settings', label: state.texts.settings, Icon: Settings },
    { action: 'refresh', label: state.texts.refreshTrayIcons, Icon: RefreshCw },
  ]

  // Official Liquid Glass SURFACE_CARD surface fills + shadows (glass-card.tsx & glass-popup.tsx),
  // calibrated for a floating per-pixel transparent OS popup so desktop color gently shows through
  // while keeping text ultra-legible over any window or wallpaper.
  const surfaceStyle = state.highContrast
    ? undefined
    : state.dark
      ? {
          background: state.acrylic
            ? 'linear-gradient(155deg, rgba(34, 36, 44, 0.84) 0%, rgba(18, 19, 24, 0.80) 55%, rgba(26, 28, 35, 0.86) 100%)'
            : 'linear-gradient(155deg, rgba(32, 34, 41, 0.96) 0%, rgba(20, 21, 26, 0.96) 55%, rgba(26, 28, 34, 0.97) 100%)',
          boxShadow:
            '0 14px 28px rgba(0, 0, 0, 0.36), 0 3px 10px rgba(0, 0, 0, 0.22), 0 0 0 0.5px rgba(0, 0, 0, 0.30)',
        }
      : {
          background: state.acrylic
            ? 'linear-gradient(155deg, rgba(255, 255, 255, 0.88) 0%, rgba(246, 248, 253, 0.84) 55%, rgba(252, 253, 255, 0.89) 100%)'
            : 'linear-gradient(155deg, rgba(255, 255, 255, 0.97) 0%, rgba(246, 248, 252, 0.97) 55%, rgba(252, 253, 255, 0.98) 100%)',
          boxShadow:
            '0 12px 26px rgba(0, 0, 0, 0.11), 0 2px 8px rgba(0, 0, 0, 0.05), 0 0 0 0.5px rgba(0, 0, 0, 0.08)',
        }

  // Directional Liquid Glass specular bezel rim (`uBezelShine` in engine.ts + LINE in glass-popup.tsx):
  // brightest along top-left & bottom-right corners, softly tapering across the opposite corners.
  const specularRimStyle = state.highContrast
    ? undefined
    : {
        padding: '1px',
        background: state.dark
          ? 'linear-gradient(135deg, rgba(255, 255, 255, 0.62) 0%, rgba(255, 255, 255, 0.22) 26%, rgba(255, 255, 255, 0.10) 50%, rgba(255, 255, 255, 0.20) 76%, rgba(255, 255, 255, 0.44) 100%)'
          : 'linear-gradient(135deg, rgba(255, 255, 255, 0.96) 0%, rgba(255, 255, 255, 0.55) 28%, rgba(0, 0, 0, 0.06) 52%, rgba(255, 255, 255, 0.48) 78%, rgba(255, 255, 255, 0.85) 100%)',
        WebkitMask: 'linear-gradient(#fff 0 0) content-box, linear-gradient(#fff 0 0)',
        WebkitMaskComposite: 'xor' as const,
        maskComposite: 'exclude' as const,
      }

  const rowBase =
    'relative flex h-10 w-full cursor-pointer items-center gap-2.5 rounded-2xl px-3.5 text-left text-[15px] font-medium whitespace-nowrap outline-none select-none transition-colors duration-100 [&_svg]:size-4 [&_svg]:shrink-0'
  const rowHighlight = state.highContrast
    ? 'border border-transparent hover:bg-neutral-200 focus-visible:border-black dark:hover:bg-neutral-800 dark:focus-visible:border-white'
    : 'hover:bg-current/10 focus-visible:bg-current/10 focus-visible:ring-2 focus-visible:ring-[#3291FF]/70 focus-visible:ring-inset active:bg-current/15'
  const destructiveRow = state.highContrast
    ? ''
    : 'text-red-600 dark:text-red-400 hover:bg-red-600/12 dark:hover:bg-red-400/14 focus-visible:bg-red-600/12 dark:focus-visible:bg-red-400/14 active:bg-red-600/18 dark:active:bg-red-400/20'

  return (
    <div
      className={`box-border h-full w-full ${state.dark ? 'dark' : ''}`}
      lang={state.languageTag}
      style={{
        paddingLeft: HALO_X,
        paddingRight: HALO_X,
        paddingTop: HALO_TOP,
        paddingBottom: HALO_BOTTOM,
      }}
    >
      <div
        ref={cardRef}
        role="menu"
        aria-label="TrayBox"
        data-glass-tone={state.dark ? 'dark' : 'light'}
        className={`relative box-border flex h-full w-full flex-col rounded-3xl p-1.5 text-[15px] outline-none select-none ${
          state.highContrast
            ? 'border-2 border-black bg-white text-black dark:border-white dark:bg-black dark:text-white'
            : 'text-neutral-900 dark:text-white'
        }`}
        style={surfaceStyle}
      >
        {!state.highContrast && (
          <>
            <span
              aria-hidden
              className="pointer-events-none absolute inset-0 rounded-[inherit]"
              style={specularRimStyle}
            />
            <span
              aria-hidden
              className="pointer-events-none absolute inset-px rounded-[23px]"
              style={{
                boxShadow: state.dark
                  ? 'inset 0 1px 0 rgba(255, 255, 255, 0.14), inset 0 -1px 0 rgba(0, 0, 0, 0.25)'
                  : 'inset 0 1px 0 rgba(255, 255, 255, 0.85), inset 0 -1px 0 rgba(0, 0, 0, 0.04)',
              }}
            />
          </>
        )}

        <div ref={listRef} data-glass-list="" className="relative z-10 flex w-max min-w-full flex-col">
          {entries.map(({ action, label, Icon }) => (
            <button
              key={action}
              type="button"
              role="menuitem"
              data-quick-menu-item=""
              className={`${rowBase} ${rowHighlight}`}
              onClick={() => sendToHost({ type: 'quickMenuAction', action })}
            >
              <Icon strokeWidth={1.9} aria-hidden />
              <span className="min-w-0 flex-1 truncate">{label}</span>
            </button>
          ))}

          <div
            role="separator"
            className={`mx-3.5 my-1 h-px shrink-0 ${
              state.highContrast ? 'bg-black dark:bg-white' : 'bg-current/15'
            }`}
          />

          <button
            type="button"
            role="menuitem"
            data-quick-menu-item=""
            data-destructive=""
            className={`${rowBase} ${rowHighlight} ${destructiveRow}`}
            onClick={() => sendToHost({ type: 'quickMenuAction', action: 'exit' })}
          >
            <Power strokeWidth={1.9} aria-hidden />
            <span className="min-w-0 flex-1 truncate">{state.texts.exitAndRestore}</span>
          </button>
        </div>
      </div>
    </div>
  )
}

export default QuickMenuView
