'use client'

import { Field } from '@ui-sdk/react/field'
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'

import { sendToHost } from '@/bridge/hostBridge'
import type { TextsDto } from '@/bridge/types'
import {
  GlassDialog,
  GlassDialogClose,
  GlassDialogContent,
  GlassDialogFooter,
  GlassDialogTitle,
} from '@/components/liquid-glass/glass-dialog'
import { GlassInput, GlassInputError } from '@/components/liquid-glass/glass-input'

export interface GroupEditorDialogProps {
  open: boolean
  mode: 'create' | 'rename'
  initialName: string
  groupId?: string
  texts: TextsDto
  serverError: { requestId: number; message: string } | null
  closedRequestId?: number
  onClose: () => void
}

interface Deferred {
  promise: Promise<void>
  resolve: () => void
  reject: (error: Error) => void
}

interface PendingSubmit extends Deferred {
  id: number
  fromAction: boolean
}

/** Request ids are unique for the life of the app, so a stale host reply can never match a new submit. */
let requestSeq = 0
const nextRequestId = () => ++requestSeq

function defer(): Deferred {
  let resolve!: () => void
  let reject!: (error: Error) => void
  const promise = new Promise<void>((res, rej) => {
    resolve = res
    reject = rej
  })
  return { promise, resolve, reject }
}

/**
 * The create/rename group pane. It sends one request per submit and stays open until the host
 * reports that exact request closed (`closedRequestId`) or failed (`serverError`). A failed
 * request keeps the name in place, shakes the field and shows the host's message beneath it.
 */
export function GroupEditorDialog({
  open,
  mode,
  initialName,
  groupId,
  texts,
  serverError,
  closedRequestId,
  onClose,
}: GroupEditorDialogProps) {
  const [name, setName] = useState(initialName)
  const [submittedId, setSubmittedId] = useState<number | null>(null)
  const contentRef = useRef<HTMLDivElement>(null)
  const pendingRef = useRef<PendingSubmit | null>(null)
  const closedOnceRef = useRef(false)
  const initialNameRef = useRef(initialName)
  initialNameRef.current = initialName

  const closeOnce = useCallback(() => {
    if (closedOnceRef.current) return
    closedOnceRef.current = true
    onClose()
  }, [onClose])

  // Every opening starts clean: the requested name, no request in flight, no latched close.
  useLayoutEffect(() => {
    if (!open) return
    closedOnceRef.current = false
    pendingRef.current = null
    setSubmittedId(null)
    setName(initialNameRef.current)
  }, [open])

  // Focus the field and select its text once the dialog's pane is on the page.
  useEffect(() => {
    if (!open) return
    let frame = 0
    let attempts = 0
    let cancelled = false
    const focus = () => {
      if (cancelled) return
      const input = contentRef.current?.querySelector<HTMLInputElement>('input')
      if (input) {
        input.focus()
        input.select()
        return
      }
      if (attempts++ < 12) frame = requestAnimationFrame(focus)
    }
    frame = requestAnimationFrame(focus)
    return () => {
      cancelled = true
      cancelAnimationFrame(frame)
    }
  }, [open])

  // The host finished the request: settle the waiting close button and ask the parent to close.
  // A close button's own pending action closes the pane once its promise settles; a submit from
  // Enter has no such action, so it closes here.
  useEffect(() => {
    if (!open) return
    const pending = pendingRef.current
    if (!pending || closedRequestId !== pending.id) return
    pendingRef.current = null
    pending.resolve()
    if (pending.fromAction) {
      // The close button's action hides the pane in its own promise callback; this is the
      // fallback that still settles the parent if that hide reports no open-change.
      queueMicrotask(closeOnce)
    } else {
      closeOnce()
    }
  }, [open, closedRequestId, closeOnce])

  // The host rejected the request: keep the pane open, with the message under the field.
  useEffect(() => {
    if (!open) return
    const pending = pendingRef.current
    if (!pending || serverError?.requestId !== pending.id) return
    pendingRef.current = null
    pending.reject(new Error(serverError.message))
  }, [open, serverError])

  // A pane closed while a request was in flight (the host closed it) settles that request too.
  useEffect(() => {
    if (open) return
    const pending = pendingRef.current
    if (!pending) return
    pendingRef.current = null
    pending.resolve()
  }, [open])

  const beginSubmit = useCallback(
    (fromAction: boolean): Promise<void> => {
      if (!open) return Promise.resolve()
      const running = pendingRef.current
      if (running) return running.promise

      const requestId = nextRequestId()
      const requestName = name.trim()
      setSubmittedId(requestId)

      const waiter = defer()
      pendingRef.current = { id: requestId, fromAction, ...waiter }

      if (mode === 'create') {
        sendToHost({ type: 'groupCreate', requestId, name: requestName })
      } else {
        sendToHost({ type: 'groupRename', requestId, groupId: groupId ?? '', name: requestName })
      }
      return waiter.promise
    },
    [open, name, mode, groupId],
  )

  const submitFromButton = useCallback(() => beginSubmit(true), [beginSubmit])

  const errorMessage =
    submittedId !== null && serverError?.requestId === submittedId ? serverError.message : null

  return (
    <GlassDialog
      open={open}
      onOpenChange={(next) => {
        if (!next) closeOnce()
      }}
    >
      <GlassDialogContent>
        <GlassDialogTitle>{mode === 'create' ? texts.newGroup : texts.renameGroup}</GlassDialogTitle>
        <div ref={contentRef} className="pt-1">
          <Field name="groupName" invalid={errorMessage ? true : undefined} className="w-full">
            <GlassInput
              value={name}
              onValueChange={(next) => {
                setName(next)
                setSubmittedId(null)
              }}
              maxLength={32}
              placeholder={texts.groupNameExample}
              aria-label={texts.groupName}
              clearable
              autoComplete="off"
              className="w-full"
              inputClassName="!text-[13px]"
              onKeyDown={(event) => {
                if (event.key !== 'Enter' || event.nativeEvent.isComposing) return
                event.preventDefault()
                void beginSubmit(false).catch(() => {})
              }}
            />
            {errorMessage ? <GlassInputError hideAfter={0}>{errorMessage}</GlassInputError> : null}
          </Field>
        </div>
        <GlassDialogFooter>
          <GlassDialogClose variant="quiet">{texts.cancel}</GlassDialogClose>
          <GlassDialogClose variant="solid" action={submitFromButton}>
            {texts.save}
          </GlassDialogClose>
        </GlassDialogFooter>
      </GlassDialogContent>
    </GlassDialog>
  )
}

export default GroupEditorDialog
