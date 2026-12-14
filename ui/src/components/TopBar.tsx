import { ArrowLeft, Settings } from 'lucide-react'
import { useEffect, useState, type PointerEvent } from 'react'

import { sendToHost } from '@/bridge/hostBridge'
import type { MainStateSnapshot, PanelView, TextsDto } from '@/bridge/types'
import { GlassButton } from '@/components/liquid-glass/glass-button'
import {
  GlassButtonGroup,
  GlassButtonGroupItem,
  GlassButtonGroupSeparator,
} from '@/components/liquid-glass/glass-button-group'

function headingFor(view: PanelView, texts: TextsDto): { title: string; subtitle: string } {
  switch (view) {
    case 'Box':
      return { title: 'TrayBox', subtitle: texts.trayIcons }
    case 'Manage':
      return { title: texts.settings, subtitle: 'TrayBox' }
    case 'Appearance':
      return { title: texts.appearanceAndStartup, subtitle: texts.appearanceHint }
    case 'Icons':
      return { title: texts.trayIcons, subtitle: texts.trayIconsHint }
    case 'Menu':
      return { title: 'TrayBox', subtitle: texts.trayTools }
    default:
      return { title: 'TrayBox', subtitle: texts.trayIcons }
  }
}

const WINDOW_DRAG_THRESHOLD_PX = 4
let windowDragSeq = 0
let activeDragCleanup: (() => void) | null = null

function handleDragPointerDown(e: PointerEvent<HTMLElement>) {
  if (e.button !== 0 || !e.isPrimary) return
  const target = e.target as HTMLElement | null
  if (target?.closest('button, a, input, select, textarea, [role="button"], [data-no-drag]')) {
    return
  }

  activeDragCleanup?.()

  const pointerId = e.pointerId
  const startX = e.clientX
  const startY = e.clientY
  const seq = ++windowDragSeq
  let started = false

  const finish = () => {
    window.removeEventListener('pointermove', onMove, true)
    window.removeEventListener('pointerup', onUp, true)
    window.removeEventListener('pointercancel', onUp, true)
    window.removeEventListener('blur', finish)
    if (activeDragCleanup === finish) activeDragCleanup = null
    if (started) {
      started = false
      sendToHost({ type: 'windowDragEnd', seq })
    }
  }

  const onMove = (ev: globalThis.PointerEvent) => {
    if (ev.pointerId !== pointerId) return
    if (ev.pointerType === 'mouse' && (ev.buttons & 1) === 0) {
      finish()
      return
    }
    if (!started) {
      if (Math.hypot(ev.clientX - startX, ev.clientY - startY) < WINDOW_DRAG_THRESHOLD_PX) {
        return
      }
      started = true
      sendToHost({ type: 'windowDragStart', seq })
    }
  }

  const onUp = (ev: globalThis.PointerEvent) => {
    if (ev.pointerId !== pointerId) return
    finish()
  }

  activeDragCleanup = finish
  window.addEventListener('pointermove', onMove, true)
  window.addEventListener('pointerup', onUp, true)
  window.addEventListener('pointercancel', onUp, true)
  window.addEventListener('blur', finish)
}

function TrafficLights({
  closeLabel,
  minimizeLabel,
  highContrast,
}: {
  closeLabel: string
  minimizeLabel: string
  highContrast: boolean
}) {
  const [focused, setFocused] = useState(true)

  useEffect(() => {
    const onFocus = () => setFocused(true)
    const onBlur = () => setFocused(false)
    window.addEventListener('focus', onFocus)
    window.addEventListener('blur', onBlur)
    return () => {
      window.removeEventListener('focus', onFocus)
      window.removeEventListener('blur', onBlur)
    }
  }, [])

  const glyphVisibility = highContrast
    ? 'opacity-100'
    : 'opacity-0 transition-opacity duration-100 group-hover/lights:opacity-100 group-focus-within/lights:opacity-100'

  const closeTone = highContrast
    ? 'border border-[CanvasText] bg-[Canvas] text-[CanvasText]'
    : focused
      ? 'bg-[#FF5F57] text-[#4D0000]/80 shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.16),inset_0_1px_0.5px_rgba(255,255,255,0.38)] active:brightness-90'
      : 'bg-black/[0.14] text-[#4D0000]/80 shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.08)] dark:bg-white/[0.18] group-hover/lights:bg-[#FF5F57] group-hover/lights:shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.16),inset_0_1px_0.5px_rgba(255,255,255,0.38)]'

  const minimizeTone = highContrast
    ? 'border border-[CanvasText] bg-[Canvas] text-[CanvasText]'
    : focused
      ? 'bg-[#FEBC2E] text-[#6E3E00]/85 shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.15),inset_0_1px_0.5px_rgba(255,255,255,0.42)] active:brightness-90'
      : 'bg-black/[0.14] text-[#6E3E00]/85 shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.08)] dark:bg-white/[0.18] group-hover/lights:bg-[#FEBC2E] group-hover/lights:shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.15),inset_0_1px_0.5px_rgba(255,255,255,0.42)]'

  const disabledZoomTone = highContrast
    ? 'border border-[CanvasText]/40 bg-transparent'
    : 'bg-black/[0.10] shadow-[inset_0_0_0_0.5px_rgba(0,0,0,0.06)] dark:bg-white/[0.14] dark:shadow-[inset_0_0_0_0.5px_rgba(255,255,255,0.08)]'

  return (
    <div
      data-no-drag
      className="group/lights flex shrink-0 items-center gap-2 py-1"
      role="group"
      aria-label="TrayBox"
    >
      <button
        type="button"
        aria-label={closeLabel}
        title={closeLabel}
        onClick={() => sendToHost({ type: 'windowClose' })}
        className={`relative flex size-3 cursor-default items-center justify-center rounded-full outline-none transition-colors duration-150 after:absolute after:-inset-1 after:content-[''] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#3291FF] ${closeTone}`}
      >
        <svg
          width="8"
          height="8"
          viewBox="0 0 8 8"
          aria-hidden="true"
          className={glyphVisibility}
        >
          <path
            d="M1.75 1.75L6.25 6.25M6.25 1.75L1.75 6.25"
            stroke="currentColor"
            strokeWidth="1.35"
            strokeLinecap="round"
          />
        </svg>
      </button>

      <button
        type="button"
        aria-label={minimizeLabel}
        title={minimizeLabel}
        onClick={() => sendToHost({ type: 'windowMinimize' })}
        className={`relative flex size-3 cursor-default items-center justify-center rounded-full outline-none transition-colors duration-150 after:absolute after:-inset-1 after:content-[''] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#3291FF] ${minimizeTone}`}
      >
        <svg
          width="8"
          height="8"
          viewBox="0 0 8 8"
          aria-hidden="true"
          className={glyphVisibility}
        >
          <path
            d="M1.5 4H6.5"
            stroke="currentColor"
            strokeWidth="1.35"
            strokeLinecap="round"
          />
        </svg>
      </button>

      <span
        aria-hidden="true"
        className={`size-3 rounded-full ${disabledZoomTone}`}
      />
    </div>
  )
}

export function TopBar({ snapshot }: { snapshot: MainStateSnapshot }) {
  const { view, organizing, texts, appearance } = snapshot
  const { title, subtitle } = headingFor(view, texts)

  useEffect(() => () => { activeDragCleanup?.() }, [])

  return (
    <div className="flex flex-col gap-2 select-none">
      {/* Top chrome row: macOS traffic lights on the top-left aligned horizontally with the Organize pill */}
      <div
        data-window-drag
        onPointerDown={handleDragPointerDown}
        className="flex h-8 items-center justify-between gap-2 cursor-default"
      >
        <TrafficLights
          closeLabel={texts.close}
          minimizeLabel={texts.minimize}
          highContrast={appearance.highContrast}
        />

        <div className="h-full min-w-0 flex-1" />

        {view === 'Box' && (
          <GlassButtonGroup size="sm" material="clear" tempo="quick" aria-label={texts.trayTools}>
            <GlassButtonGroupItem
              aria-label={organizing ? texts.doneOrganizing : texts.organizeIcons}
              title={texts.organizeHint}
              className={organizing ? 'font-medium text-blue-600 dark:text-blue-400' : ''}
              onClick={() => sendToHost({ type: 'toggleOrganize' })}
            >
              {organizing ? texts.done : texts.organize}
            </GlassButtonGroupItem>
            <GlassButtonGroupSeparator />
            <GlassButtonGroupItem
              aria-label={texts.settings}
              title={texts.settings}
              onClick={() => sendToHost({ type: 'navigate', view: 'Manage' })}
            >
              <Settings size={15} strokeWidth={1.8} style={{ width: 15, height: 15 }} />
            </GlassButtonGroupItem>
          </GlassButtonGroup>
        )}
      </div>

      {/* View title row (empty space also drags the window smoothly) */}
      <header
        onPointerDown={handleDragPointerDown}
        className="flex items-center gap-2.5"
      >
        {view !== 'Box' && (
          <div className="flex shrink-0 items-center justify-start">
            <GlassButton
              size="sm"
              className="w-8 !px-0"
              aria-label={texts.back}
              title={texts.back}
              onClick={() => sendToHost({ type: 'navigateBack' })}
            >
              <ArrowLeft size={16} strokeWidth={1.8} style={{ width: 16, height: 16 }} />
            </GlassButton>
          </div>
        )}

        <div className="min-w-0 flex-1">
          <h1 className="truncate text-[18px] font-semibold tracking-tight leading-tight">{title}</h1>
          <p className="text-[12px] leading-snug text-neutral-600 dark:text-neutral-400">{subtitle}</p>
        </div>
      </header>
    </div>
  )
}

export default TopBar
