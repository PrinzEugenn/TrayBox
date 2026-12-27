import { ArrowLeft, Minus, X } from 'lucide-react'
import { useEffect, type PointerEvent } from 'react'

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

export function TopBar({ snapshot }: { snapshot: MainStateSnapshot }) {
  const { view, texts } = snapshot
  const { title, subtitle } = headingFor(view, texts)

  useEffect(() => () => { activeDragCleanup?.() }, [])

  return (
    <header
      data-window-drag
      onPointerDown={handleDragPointerDown}
      className="flex items-center justify-between gap-2.5 select-none cursor-default"
    >
      <div className="flex min-w-0 flex-1 items-center gap-2.5">
        {view !== 'Box' && (
          <GlassButton
            size="sm"
            className="w-8 !px-0"
            aria-label={texts.back}
            title={texts.back}
            onClick={() => sendToHost({ type: 'navigateBack' })}
          >
            <ArrowLeft size={16} strokeWidth={1.8} style={{ width: 16, height: 16 }} />
          </GlassButton>
        )}

        <div className="min-w-0 flex-1">
          <h1 className="truncate text-[18px] font-semibold tracking-tight leading-tight">{title}</h1>
          <p className="truncate text-[12px] leading-snug text-neutral-600 dark:text-neutral-400">{subtitle}</p>
        </div>
      </div>

      <GlassButtonGroup
        data-no-drag
        size="sm"
        material="clear"
        tempo="quick"
        aria-label="TrayBox"
      >
        <GlassButtonGroupItem
          aria-label={texts.minimize}
          title={texts.minimize}
          className="transition-colors duration-200 ease-out hover:bg-black/8 active:bg-black/14 dark:hover:bg-white/12 dark:active:bg-white/18"
          onClick={() => sendToHost({ type: 'windowMinimize' })}
        >
          <Minus size={14} strokeWidth={1.9} style={{ width: 14, height: 14 }} />
        </GlassButtonGroupItem>
        <GlassButtonGroupSeparator />
        <GlassButtonGroupItem
          aria-label={texts.close}
          title={texts.close}
          className="transition-colors duration-200 ease-out hover:bg-red-500/85 hover:text-white active:bg-red-600/90 dark:hover:bg-red-500/80 dark:hover:text-white dark:active:bg-red-600/85"
          onClick={() => sendToHost({ type: 'windowClose' })}
        >
          <X size={14} strokeWidth={1.9} style={{ width: 14, height: 14 }} />
        </GlassButtonGroupItem>
      </GlassButtonGroup>
    </header>
  )
}

export default TopBar
