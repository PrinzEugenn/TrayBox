import { Undo2 } from 'lucide-react'

import { sendToHost } from '@/bridge/hostBridge'
import { GlassButton } from '@/components/liquid-glass/glass-button'

export function StatusUndoBar({
  status,
  canUndo,
  undoText,
}: {
  status: string
  canUndo: boolean
  undoText: string
}) {
  return (
    <div className="flex min-h-[34px] items-center justify-between gap-2 pt-1">
      <span
        role="status"
        aria-live="polite"
        className="min-w-0 flex-1 truncate text-[12px] leading-snug text-neutral-600 dark:text-neutral-300/80"
      >
        {status}
      </span>
      {canUndo && (
        <GlassButton
          size="sm"
          material="clear"
          tempo="quick"
          icon={<Undo2 size={14} strokeWidth={1.9} />}
          iconPosition="start"
          aria-label={undoText}
          onClick={() => sendToHost({ type: 'undo' })}
        >
          {undoText}
        </GlassButton>
      )}
    </div>
  )
}

export default StatusUndoBar
