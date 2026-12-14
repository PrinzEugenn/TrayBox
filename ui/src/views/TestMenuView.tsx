import { Home, Power, RefreshCw, Settings, type LucideIcon } from 'lucide-react'

import { sendToHost } from '@/bridge/hostBridge'
import type { TextsDto } from '@/bridge/types'

type TestMenuAction = 'open' | 'refresh' | 'settings' | 'exit'

interface TestMenuEntry {
  action: TestMenuAction
  label: string
  Icon: LucideIcon
}

/**
 * The test-menu view kept from the old RenderMenu(): the four entries that exercised opening,
 * refreshing, navigating to settings and quitting. The caller renders it only when
 * `!snapshot.isPublicBuild && snapshot.view === 'Menu'`; this component itself only needs texts.
 */
export function TestMenuView({ texts }: { texts: TextsDto }) {
  const entries: TestMenuEntry[] = [
    { action: 'open', label: texts.openTrayBox, Icon: Home },
    { action: 'refresh', label: texts.refreshTrayIcons, Icon: RefreshCw },
    { action: 'settings', label: texts.settings, Icon: Settings },
    { action: 'exit', label: texts.exitAndRestore, Icon: Power },
  ]

  return (
    <div className="flex flex-col gap-0.5">
      {entries.map(({ action, label, Icon }) => (
        <button
          key={action}
          type="button"
          className="flex w-full cursor-pointer items-center gap-3 rounded-xl px-3 py-2 text-left text-[13px] font-medium text-neutral-800 outline-none transition-colors duration-100 hover:bg-black/[0.06] focus-visible:ring-2 focus-visible:ring-[#3291FF] dark:text-neutral-100 dark:hover:bg-white/10"
          onClick={() => sendToHost({ type: 'testMenuAction', action })}
        >
          <span aria-hidden className="flex h-5 w-5 shrink-0 items-center justify-center">
            <Icon size={18} strokeWidth={1.8} />
          </span>
          <span className="min-w-0 flex-1 truncate">{label}</span>
        </button>
      ))}
    </div>
  )
}

export default TestMenuView
