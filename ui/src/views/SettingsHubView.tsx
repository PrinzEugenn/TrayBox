'use client'

import { ChevronRight, LayoutGrid, Palette } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'

import { sendToHost } from '@/bridge/hostBridge'
import type { LanguageChoice, MainStateSnapshot } from '@/bridge/types'
import { GlassTabs } from '@/components/liquid-glass/glass-tabs'

export interface SettingsHubViewProps {
  snapshot: MainStateSnapshot
}

const CARD =
  'rounded-[18px] border border-black/[0.08] bg-white/60 px-4 py-3 dark:border-white/[0.11] dark:bg-white/[0.06]'

const CARD_LINK =
  'flex w-full items-center gap-2.5 text-left outline-none transition-colors duration-150 hover:bg-white/80 focus-visible:ring-2 focus-visible:ring-[#3291FF] focus-visible:ring-inset dark:hover:bg-white/[0.09]'

/** The settings landing page: two shortcuts into their panes, and the language segmented control. */
export function SettingsHubView({ snapshot }: SettingsHubViewProps) {
  const { texts, appearance } = snapshot
  const languageCardRef = useRef<HTMLDivElement>(null)
  const [stacked, setStacked] = useState(false)

  // The language row keeps its label beside the control until the card is too narrow for both.
  useEffect(() => {
    const card = languageCardRef.current
    if (!card) return
    setStacked(card.clientWidth < 360)
    const observer = new ResizeObserver((entries) => {
      const width = entries[0]?.contentRect.width ?? card.clientWidth
      setStacked(width < 360)
    })
    observer.observe(card)
    return () => observer.disconnect()
  }, [])

  return (
    <div className="flex flex-col gap-2.5">
      <button
        type="button"
        aria-label={texts.appearanceAndStartup}
        onClick={() => sendToHost({ type: 'navigate', view: 'Appearance' })}
        className={`${CARD} ${CARD_LINK}`}
      >
        <span
          aria-hidden
          className="flex size-8 shrink-0 items-center justify-center rounded-[11px] bg-black/[0.05] dark:bg-white/[0.08]"
        >
          <Palette size={17} strokeWidth={1.8} />
        </span>
        <span className="flex min-w-0 flex-1 flex-col gap-0.5">
          <span className="truncate text-[13px] font-semibold">{texts.appearanceAndStartup}</span>
          <span className="truncate text-[11px] text-black/50 dark:text-white/50">
            {texts.appearanceLinkHint}
          </span>
        </span>
        <ChevronRight aria-hidden size={16} strokeWidth={1.8} className="shrink-0 opacity-40" />
      </button>

      <button
        type="button"
        aria-label={texts.trayIcons}
        onClick={() => sendToHost({ type: 'navigate', view: 'Icons' })}
        className={`${CARD} ${CARD_LINK}`}
      >
        <span
          aria-hidden
          className="flex size-8 shrink-0 items-center justify-center rounded-[11px] bg-black/[0.05] dark:bg-white/[0.08]"
        >
          <LayoutGrid size={17} strokeWidth={1.8} />
        </span>
        <span className="flex min-w-0 flex-1 flex-col gap-0.5">
          <span className="truncate text-[13px] font-semibold">{texts.trayIcons}</span>
          <span className="truncate text-[11px] text-black/50 dark:text-white/50">
            {texts.trayIconsLinkHint}
          </span>
        </span>
        <ChevronRight aria-hidden size={16} strokeWidth={1.8} className="shrink-0 opacity-40" />
      </button>

      <div
        ref={languageCardRef}
        className={`${CARD} flex gap-2.5 ${stacked ? 'flex-col items-stretch' : 'items-center justify-between'}`}
      >
        <span className="text-[13px] font-semibold">{texts.language}</span>
        <GlassTabs<LanguageChoice>
          aria-label={texts.language}
          size="sm"
          value={appearance.language}
          onValueChange={(language) => sendToHost({ type: 'setLanguage', language })}
          options={[
            { value: 'system', label: texts.systemDefault },
            { value: 'zh-Hans', label: '简体中文' },
            { value: 'en', label: 'English' },
          ]}
          className={stacked ? 'w-full [&_[role=radio]]:flex-1' : ''}
        />
      </div>
    </div>
  )
}

export default SettingsHubView
