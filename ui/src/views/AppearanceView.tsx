'use client'

import { Folder } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'

import { sendToHost } from '@/bridge/hostBridge'
import {
  formatTemplate,
  type BoxIconSize,
  type MainStateSnapshot,
  type ThemeChoice,
} from '@/bridge/types'
import { RangeSlider } from '@/components/liquid-glass/controls/RangeSlider'
import { Switch } from '@/components/liquid-glass/controls/Switch'
import { GlassTabs } from '@/components/liquid-glass/glass-tabs'

export interface AppearanceViewProps {
  snapshot: MainStateSnapshot
  onThemeSwitch?: (next: ThemeChoice, anchor: HTMLElement | null) => void
}

/** Width below which a setting card puts its control under its label. */
const NARROW = 360

const CARD =
  'rounded-[18px] border border-black/[0.08] bg-white/60 px-4 py-3 dark:border-white/[0.11] dark:bg-white/[0.06]'

const ICON_SIZES = ['12', '16', '20', '24'] as const

function SettingCard({ stacked, children }: { stacked: boolean; children: ReactNode }) {
  return (
    <div
      data-stacked={stacked ? 'true' : 'false'}
      className={`${CARD} flex gap-3 ${
        stacked ? 'flex-col items-stretch' : 'items-center justify-between'
      }`}
    >
      {children}
    </div>
  )
}

function CardLabel({ title, hint }: { title: string; hint?: string }) {
  return (
    <span className="flex min-w-0 flex-col gap-0.5">
      <span className="text-[13px] font-semibold">{title}</span>
      {hint && (
        <span className="text-[11px] leading-snug text-black/50 dark:text-white/50">{hint}</span>
      )}
    </span>
  )
}

function SectionHeading({ children }: { children: ReactNode }) {
  return (
    <h2 className="px-1 pt-1 text-[12px] font-semibold text-black/55 dark:text-white/55">
      {children}
    </h2>
  )
}

/**
 * The Appearance settings pane: the appearance section (theme, box icon size, icon
 * names, Acrylic and its tint) and the startup section. A setting card lays its
 * control beside its label, and stacks it underneath once the pane is narrower
 * than 360 px.
 */
export function AppearanceView({ snapshot, onThemeSwitch }: AppearanceViewProps) {
  const { appearance, texts } = snapshot
  const resolvedDark = appearance.resolvedDark
  const containerRef = useRef<HTMLDivElement>(null)
  const themeAnchorRef = useRef<HTMLDivElement>(null)
  const [stacked, setStacked] = useState(false)

  useEffect(() => {
    const container = containerRef.current
    if (!container) return

    const measure = () => setStacked(container.clientWidth < NARROW)
    measure()

    if (typeof ResizeObserver === 'undefined') {
      window.addEventListener('resize', measure)
      return () => window.removeEventListener('resize', measure)
    }

    const observer = new ResizeObserver((entries) => {
      const width = entries[0]?.contentRect.width ?? container.clientWidth
      setStacked(width < NARROW)
    })
    observer.observe(container)
    return () => observer.disconnect()
  }, [])

  const tintDisabled = !appearance.acrylic

  return (
    <div
      ref={containerRef}
      data-stacked={stacked ? 'true' : 'false'}
      className="flex flex-col gap-3"
    >
      <section className="flex flex-col gap-1.5" aria-label={texts.appearance}>
        <SectionHeading>{texts.appearance}</SectionHeading>

        <SettingCard stacked={stacked}>
          <CardLabel title={texts.theme} />
          <div ref={themeAnchorRef} className={stacked ? 'flex w-full' : 'flex shrink-0'}>
            <GlassTabs<ThemeChoice>
              size="sm"
              aria-label={texts.theme}
              value={appearance.theme}
              onValueChange={(theme) => {
                onThemeSwitch?.(theme, themeAnchorRef.current)
                sendToHost({ type: 'setTheme', theme })
              }}
              options={[
                { value: 'system', label: texts.systemDefault },
                { value: 'light', label: texts.light },
                { value: 'dark', label: texts.dark },
              ]}
              className={stacked ? 'w-full [&_[role=radio]]:flex-1' : ''}
            />
          </div>
        </SettingCard>

        <SettingCard stacked={stacked}>
          <CardLabel title={texts.iconSize} hint={texts.iconSizeHint} />
          <div className={`flex items-center gap-2 ${stacked ? 'w-full' : 'shrink-0'}`}>
            <span aria-hidden className="flex size-7 shrink-0 items-center justify-center">
              <Folder size={appearance.boxIconSize} strokeWidth={1.8} />
            </span>
            <GlassTabs<string>
              size="sm"
              aria-label={texts.iconSize}
              value={String(appearance.boxIconSize)}
              onValueChange={(size) =>
                sendToHost({ type: 'setBoxIconSize', size: Number(size) as BoxIconSize })
              }
              options={ICON_SIZES.map((size) => ({
                value: size,
                label: size,
                'aria-label':
                  size === '12' ? formatTemplate(texts.defaultSizeTemplate, 12) : undefined,
              }))}
              className={stacked ? 'w-full [&_[role=radio]]:flex-1' : ''}
            />
          </div>
        </SettingCard>

        <SettingCard stacked={stacked}>
          <div
            className={
              stacked
                ? 'w-full [&>div]:w-full [&>div]:flex-col-reverse [&>div]:items-start [&>div]:gap-1.5'
                : 'w-full [&>div]:w-full [&>div]:justify-between'
            }
          >
            <Switch
              checked={appearance.showBoxIconNames}
              onChange={(value) => sendToHost({ type: 'setShowBoxIconNames', value })}
              label={texts.showNames}
              labelSide="left"
              theme={resolvedDark ? 'dark' : 'light'}
            />
          </div>
        </SettingCard>

        <SettingCard stacked={stacked}>
          <div
            className={
              stacked
                ? 'w-full [&>div]:w-full [&>div]:flex-col-reverse [&>div]:items-start [&>div]:gap-1.5'
                : 'w-full [&>div]:w-full [&>div]:justify-between'
            }
          >
            <Switch
              checked={appearance.acrylic}
              onChange={(value) => sendToHost({ type: 'setAcrylic', value })}
              label={texts.systemAcrylic}
              description={texts.acrylicHint}
              labelSide="left"
              theme={resolvedDark ? 'dark' : 'light'}
            />
          </div>
        </SettingCard>

        <SettingCard stacked={stacked}>
          <div className={`flex w-full flex-col gap-1 ${tintDisabled ? 'opacity-40' : ''}`}>
            <div
              aria-disabled={tintDisabled ? true : undefined}
              inert={tintDisabled}
              className={tintDisabled ? 'pointer-events-none' : ''}
            >
              <RangeSlider
                min={80}
                max={100}
                step={1}
                value={appearance.opacity}
                label={texts.tint}
                showValue={true}
                theme={resolvedDark ? 'dark' : 'light'}
                onChange={(value) => sendToHost({ type: 'setOpacity', value })}
              />
            </div>
            <span className="px-1 text-[11px] leading-snug text-black/50 dark:text-white/50">
              {texts.tintHint}
            </span>
          </div>
        </SettingCard>
      </section>

      <section className="flex flex-col gap-1.5" aria-label={texts.startup}>
        <SectionHeading>{texts.startup}</SectionHeading>

        <SettingCard stacked={stacked}>
          <div
            className={
              stacked
                ? 'w-full [&>div]:w-full [&>div]:flex-col-reverse [&>div]:items-start [&>div]:gap-1.5'
                : 'w-full [&>div]:w-full [&>div]:justify-between'
            }
          >
            <Switch
              checked={appearance.startupEnabled}
              onChange={(value) => sendToHost({ type: 'setStartup', value })}
              label={texts.startAtSignIn}
              description={texts.startAtSignInHint}
              labelSide="left"
              theme={resolvedDark ? 'dark' : 'light'}
            />
          </div>
        </SettingCard>
      </section>
    </div>
  )
}

export default AppearanceView
