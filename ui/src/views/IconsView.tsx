'use client'

import { Info, Search } from 'lucide-react'
import { memo, useMemo, useState, type ReactNode } from 'react'

import { getCachedIconUrl, sendToHost } from '@/bridge/hostBridge'
import {
  formatTemplate,
  type IconSettingRowDto,
  type MainStateSnapshot,
  type UnavailableIconDto,
} from '@/bridge/types'
import { Checkbox } from '@/components/liquid-glass/controls/Checkbox'
import { GlassButton } from '@/components/liquid-glass/glass-button'
import { GlassInput } from '@/components/liquid-glass/glass-input'
import {
  GlassPopover,
  GlassPopoverContent,
  GlassPopoverTitle,
  GlassPopoverTrigger,
} from '@/components/liquid-glass/glass-popover'

export interface IconsViewProps {
  snapshot: MainStateSnapshot
}

const ROW =
  'flex items-center gap-2.5 rounded-[14px] border border-black/[0.08] bg-white/60 px-3 py-2 dark:border-white/[0.11] dark:bg-white/[0.06]'

function AppIcon({ itemKey }: { itemKey: string }) {
  const url = getCachedIconUrl(itemKey)
  if (!url) {
    return (
      <span
        aria-hidden
        className="size-5 shrink-0 rounded-[5px] bg-black/[0.08] dark:bg-white/[0.12]"
      />
    )
  }
  return (
    <img
      src={url}
      alt=""
      width={20}
      height={20}
      draggable={false}
      className="size-5 shrink-0 object-contain"
    />
  )
}

function IconSection({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="flex flex-col gap-1.5">
      <h2 className="px-1 text-[12px] font-semibold text-black/55 dark:text-white/55">{title}</h2>
      <ul className="flex list-none flex-col gap-1.5">{children}</ul>
    </section>
  )
}

function StatusLine({ children }: { children: ReactNode }) {
  return (
    <li
      role="status"
      className="list-none px-1 text-[12px] leading-snug text-black/50 dark:text-white/50"
    >
      {children}
    </li>
  )
}

/** One item of the unavailable list: visible label + cause summary, with a glass popover for source details. */
const UnavailableRow = memo(function UnavailableRow({
  item,
  texts,
}: {
  item: UnavailableIconDto
  texts: MainStateSnapshot['texts']
}) {
  return (
    <li className={`${ROW} items-start justify-between`}>
      <div className="flex min-w-0 flex-1 flex-col gap-0.5">
        <span className="truncate text-[13px] font-semibold text-neutral-900 dark:text-white">
          {item.label}
        </span>
        <p className="m-0 text-[11px] leading-snug text-black/55 dark:text-white/55">
          {item.detail}
        </p>
      </div>
      <GlassPopover tempo="quick" from="bottom">
        <GlassPopoverTrigger
          aria-label={formatTemplate(texts.explainIconTemplate, item.label)}
          className="h-7! w-7! shrink-0 rounded-full! px-0!"
        >
          <Info aria-hidden size={14} strokeWidth={1.8} />
        </GlassPopoverTrigger>
        <GlassPopoverContent>
          <GlassPopoverTitle>{item.label}</GlassPopoverTitle>
          <p className="px-1 text-sm leading-relaxed text-black/60 dark:text-white/60">
            {item.detail}
          </p>
          <span className="px-1 text-[11px] leading-snug text-black/45 dark:text-white/45">
            {item.source}
          </span>
        </GlassPopoverContent>
      </GlassPopover>
    </li>
  )
})

const CollectedRow = memo(function CollectedRow({
  row,
  dark,
}: {
  row: IconSettingRowDto
  dark: boolean
}) {
  return (
    <li className={ROW}>
      <AppIcon itemKey={row.key} />
      <Checkbox
        checked={true}
        label={row.label}
        theme={dark ? 'dark' : 'light'}
        onChange={() => sendToHost({ type: 'setIconBoxed', itemKey: row.key, boxed: false })}
      />
    </li>
  )
})

const AvailableRow = memo(function AvailableRow({
  row,
  dark,
}: {
  row: IconSettingRowDto
  dark: boolean
}) {
  return (
    <li className={ROW}>
      <AppIcon itemKey={row.key} />
      <Checkbox
        checked={false}
        label={row.label}
        theme={dark ? 'dark' : 'light'}
        onChange={() => sendToHost({ type: 'setIconBoxed', itemKey: row.key, boxed: true })}
      />
    </li>
  )
})

/**
 * The tray-icons settings pane: search and refresh, then the icons the host knows about,
 * split into collected, remembered-but-offline, available and unavailable. Sections with
 * nothing to show are left out; the search only narrows what is shown.
 */
export function IconsView({ snapshot }: IconsViewProps) {
  const { texts, iconsView } = snapshot
  const dark = snapshot.appearance.resolvedDark
  const [query, setQuery] = useState('')

  const needle = query.trim().toLowerCase()

  const collected = useMemo(
    () =>
      (iconsView?.collected ?? []).filter(
        (row) => needle === '' || row.label.toLowerCase().includes(needle),
      ),
    [iconsView, needle],
  )
  const offline = useMemo(
    () =>
      (iconsView?.offline ?? []).filter(
        (row) =>
          needle === '' ||
          row.label.toLowerCase().includes(needle) ||
          row.path.toLowerCase().includes(needle),
      ),
    [iconsView, needle],
  )
  const available = useMemo(
    () =>
      (iconsView?.available ?? []).filter(
        (row) => needle === '' || row.label.toLowerCase().includes(needle),
      ),
    [iconsView, needle],
  )
  const unavailable = useMemo(
    () =>
      (iconsView?.unavailable ?? []).filter(
        (item) => needle === '' || item.label.toLowerCase().includes(needle),
      ),
    [iconsView, needle],
  )

  const inspecting = iconsView?.inspecting ?? false
  const inspectFailed = iconsView?.inspectFailed ?? false
  const noMatches =
    needle !== '' &&
    collected.length === 0 &&
    offline.length === 0 &&
    available.length === 0 &&
    unavailable.length === 0

  const showUnavailable = unavailable.length > 0 || inspecting || inspectFailed

  return (
    <div className="flex flex-col gap-3.5">
      <div className="flex items-center gap-2">
        <div className="min-w-0 flex-1">
          <GlassInput
            size="sm"
            clearable
            placeholder={texts.searchIcons}
            aria-label={texts.searchIcons}
            start={<Search className="h-3.5 w-3.5 opacity-60" />}
            value={query}
            onValueChange={(value) => setQuery(value)}
            optics={{ shadow: 0.55, shadowSoftness: 2.2, shadowOffset: 0.9 }}
            className="w-full"
            inputClassName="!text-[13px]"
          />
        </div>
        <GlassButton
          size="sm"
          material="clear"
          tempo="quick"
          onClick={() => sendToHost({ type: 'refreshIcons' })}
        >
          {texts.refresh}
        </GlassButton>
      </div>

      {collected.length > 0 && (
        <IconSection title={texts.collected}>
          {collected.map((row) => (
            <CollectedRow key={row.key} row={row} dark={dark} />
          ))}
        </IconSection>
      )}

      {offline.length > 0 && (
        <IconSection title={texts.rememberedOffline}>
          {offline.map((row) => (
            <li key={row.key} className={ROW}>
              <span
                className="min-w-0 flex-1 truncate text-[13px] font-medium"
                title={row.path}
              >
                {row.label}
              </span>
              <GlassButton
                size="sm"
                aria-label={`${texts.forgetAutoCollect} · ${row.label}`}
                onClick={() => sendToHost({ type: 'forgetOffline', key: row.key })}
              >
                {texts.forgetAutoCollect}
              </GlassButton>
            </li>
          ))}
        </IconSection>
      )}

      {available.length > 0 && (
        <IconSection title={texts.available}>
          {available.map((row) => (
            <AvailableRow key={row.key} row={row} dark={dark} />
          ))}
        </IconSection>
      )}

      {showUnavailable && (
        <IconSection title={texts.unavailable}>
          {inspecting && <StatusLine>{texts.inspecting}</StatusLine>}
          {inspectFailed && <StatusLine>{texts.inspectFailed}</StatusLine>}
          {unavailable.map((item) => (
            <UnavailableRow key={item.id} item={item} texts={texts} />
          ))}
        </IconSection>
      )}

      {noMatches && (
        <p className="px-1 py-2 text-center text-[12px] text-black/50 dark:text-white/50">
          {texts.noMatchingIcons}
        </p>
      )}
    </div>
  )
}

export default IconsView
