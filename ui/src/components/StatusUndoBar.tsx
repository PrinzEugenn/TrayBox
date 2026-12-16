import { Settings, Undo2 } from 'lucide-react'

import { sendToHost } from '@/bridge/hostBridge'
import type { TextsDto } from '@/bridge/types'
import { GlassButton } from '@/components/liquid-glass/glass-button'
import {
  GlassButtonGroup,
  GlassButtonGroupItem,
  GlassButtonGroupSeparator,
} from '@/components/liquid-glass/glass-button-group'

export function StatusUndoBar({
  status,
  canUndo,
  showBoxTools,
  organizing,
  texts,
}: {
  status: string
  canUndo: boolean
  showBoxTools: boolean
  organizing: boolean
  texts: TextsDto
}) {
  return (
    <div className="flex min-h-[34px] items-center justify-between gap-2 pt-1">
      <span
        role="status"
        aria-live="polite"
        title={status || undefined}
        className="min-w-0 flex-1 truncate text-[12px] leading-snug text-neutral-600 dark:text-neutral-300/80"
      >
        {status}
      </span>
      {(canUndo || showBoxTools) && (
        <div className="flex shrink-0 items-center gap-2">
          {canUndo && (
            <GlassButton
              size="sm"
              material="clear"
              tempo="quick"
              icon={<Undo2 size={14} strokeWidth={1.9} />}
              iconPosition="start"
              aria-label={texts.undo}
              onClick={() => sendToHost({ type: 'undo' })}
            >
              {texts.undo}
            </GlassButton>
          )}
          {showBoxTools && (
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
      )}
    </div>
  )
}

export default StatusUndoBar
