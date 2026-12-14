import {
  ArrowDown,
  ArrowUp,
  ChevronLeft,
  ChevronRight,
  FolderInput,
  FolderOpen,
  MoreHorizontal,
  Pencil,
  Trash2,
} from 'lucide-react'
import { useCallback, useEffect, useRef, useState } from 'react'

import { getCachedIconUrl, sendToHost } from '@/bridge/hostBridge'
import {
  formatTemplate,
  type BoxGroupDto,
  type BoxTileDto,
  type ExternalDragFrameMsg,
  type MainStateSnapshot,
} from '@/bridge/types'
import { GroupEditorDialog } from '@/components/GroupEditorDialog'
import { GlassButton } from '@/components/liquid-glass'
import {
  GlassMenu,
  GlassMenuContent,
  GlassMenuItem,
  GlassMenuSeparator,
  GlassMenuSub,
  GlassMenuSubContent,
  GlassMenuSubTrigger,
  GlassMenuTrigger,
} from '@/components/liquid-glass/glass-menu'

declare global {
  interface Window {
    __trayboxQueryTileLayout?: (itemKey: string) => string
  }
}

export interface BoxViewProps {
  snapshot: MainStateSnapshot
  dragFrame: ExternalDragFrameMsg | null
  onLocalStatusChange: (status: string | null) => void
}

const GROUP_SPACING = 12

interface GroupDragState {
  groupId: string
  groupIndex: number
  pointerId: number
  startY: number
  grabY: number
  cardHeight: number
  cardWidth: number
  cardLeft: number
  currentTop: number
  lifted: boolean
  destination: number
  cardTops: Map<string, { index: number; top: number; height: number }>
}

interface EditorState {
  open: boolean
  mode: 'create' | 'rename'
  initialName: string
  groupId?: string
}

interface InsertionRect {
  left: number
  top: number
  height: number
}

function GripDots() {
  return (
    <svg
      width="12"
      height="16"
      viewBox="0 0 12 16"
      aria-hidden="true"
      className="shrink-0 text-neutral-500/75 dark:text-neutral-400/75"
    >
      <circle cx="3.5" cy="3" r="1.35" fill="currentColor" />
      <circle cx="8.5" cy="3" r="1.35" fill="currentColor" />
      <circle cx="3.5" cy="8" r="1.35" fill="currentColor" />
      <circle cx="8.5" cy="8" r="1.35" fill="currentColor" />
      <circle cx="3.5" cy="13" r="1.35" fill="currentColor" />
      <circle cx="8.5" cy="13" r="1.35" fill="currentColor" />
    </svg>
  )
}

export function BoxView({ snapshot, dragFrame, onLocalStatusChange }: BoxViewProps) {
  const { groups, organizing, texts, appearance, totalBoxedCount } = snapshot
  const scrollRef = useRef<HTMLDivElement>(null)
  const containerRef = useRef<HTMLDivElement>(null)
  const [editor, setEditor] = useState<EditorState>({ open: false, mode: 'create', initialName: '' })
  const [hoveredGroupId, setHoveredGroupId] = useState<string | null>(null)
  const [insertionLine, setInsertionLine] = useState<InsertionRect | null>(null)
  const [showDropHighlight, setShowDropHighlight] = useState(false)
  const [groupDrag, setGroupDrag] = useState<GroupDragState | null>(null)
  const [openTileMenuKey, setOpenTileMenuKey] = useState<string | null>(null)
  const tilePressOriginRef = useRef<{ x: number; y: number } | null>(null)
  const tilePressedPointerRef = useRef<number | null>(null)
  const tileDraggedRef = useRef(false)
  const lastReportRef = useRef<string>('')
  const groupDragRef = useRef<GroupDragState | null>(null)
  groupDragRef.current = groupDrag

  const iconSize = appearance.boxIconSize
  const tileSide = iconSize + 2 * (5 + (iconSize - 12) / 4)
  const tileWidth = tileSide + (appearance.showBoxIconNames ? 28 : 0)
  const tileHeight = tileSide + (appearance.showBoxIconNames ? 20 : 0)

  // Expose exact layout readout for automated tests (`tile-layout`).
  useEffect(() => {
    window.__trayboxQueryTileLayout = (itemKey: string) => {
      const btn = containerRef.current?.querySelector<HTMLButtonElement>(
        `button[data-item-key="${CSS.escape(itemKey)}"]`,
      )
      if (!btn) return 'missing'
      const img = btn.querySelector<HTMLElement>('[data-tile-icon]')
      const cap = btn.querySelector<HTMLElement>('[data-tile-caption]')
      const btnRect = btn.getBoundingClientRect()
      const imgRect = img?.getBoundingClientRect()
      const style = window.getComputedStyle(btn)
      const col = Math.round(btnRect.width + parseFloat(style.marginLeft) + parseFloat(style.marginRight))
      const row = Math.round(btnRect.height + parseFloat(style.marginTop) + parseFloat(style.marginBottom))
      const hasName = !!cap && cap.getBoundingClientRect().height > 0
      const iw = imgRect ? Math.round(imgRect.width) : iconSize
      const ih = imgRect ? Math.round(imgRect.height) : iconSize
      return `${iw}x${ih}:${col}x${row}:${hasName ? 'True' : 'False'}`
    }
    return () => {
      delete window.__trayboxQueryTileLayout
    }
  }, [iconSize, groups, appearance.showBoxIconNames])

  // Release fallback when WH_MOUSE_LL is absent (touch, synthetic UIA, or test windows).
  useEffect(() => {
    const finishTilePointer = (e: PointerEvent) => {
      if (tilePressedPointerRef.current === null || e.pointerId !== tilePressedPointerRef.current) return
      tilePressedPointerRef.current = null
      sendToHost({ type: 'tilePointerUp', clientX: e.clientX, clientY: e.clientY })
    }
    window.addEventListener('pointerup', finishTilePointer, true)
    window.addEventListener('pointercancel', finishTilePointer, true)
    return () => {
      window.removeEventListener('pointerup', finishTilePointer, true)
      window.removeEventListener('pointercancel', finishTilePointer, true)
    }
  }, [])

  // Handle external drag frames pushed from native WH_MOUSE_LL hook.
  useEffect(() => {
    if (!dragFrame || !dragFrame.active) {
      setHoveredGroupId(null)
      setInsertionLine(null)
      setShowDropHighlight(false)
      lastReportRef.current = ''
      return
    }

    const scroll = scrollRef.current
    const container = containerRef.current
    if (!scroll || !container) return

    const { clientX, clientY, inside, mode } = dragFrame
    const scrollRect = scroll.getBoundingClientRect()

    // Edge auto-scroll when dragging near viewport top/bottom (18px band).
    if (inside && clientX >= scrollRect.left && clientX <= scrollRect.right) {
      if (clientY >= scrollRect.top && clientY < scrollRect.top + 18 && scroll.scrollTop > 0) {
        scroll.scrollTop = Math.max(0, scroll.scrollTop - 8)
      } else if (
        clientY <= scrollRect.bottom &&
        clientY > scrollRect.bottom - 18 &&
        scroll.scrollTop < scroll.scrollHeight - scroll.clientHeight
      ) {
        scroll.scrollTop = Math.min(scroll.scrollHeight - scroll.clientHeight, scroll.scrollTop + 8)
      }
    }

    let matchedGroup: BoxGroupDto | null = null
    let beforeKey: string | null = null
    let marker: InsertionRect | null = null

    const inScroll =
      inside &&
      clientX >= scrollRect.left &&
      clientX <= scrollRect.right &&
      clientY >= scrollRect.top &&
      clientY <= scrollRect.bottom

    if (inScroll) {
      const groupEls = scroll.querySelectorAll<HTMLElement>('[data-group-card-id]')
      for (const el of groupEls) {
        const rect = el.getBoundingClientRect()
        if (clientX >= rect.left && clientX <= rect.right && clientY >= rect.top && clientY <= rect.bottom) {
          const gid = el.dataset.groupCardId ?? ''
          matchedGroup = groups.find((g) => g.id === gid) ?? null
          if (matchedGroup) {
            const tileEls = el.querySelectorAll<HTMLElement>('[data-tile-key]')
            let anchorEl: HTMLElement | null = null
            for (const tel of tileEls) {
              const tr = tel.getBoundingClientRect()
              if (clientY < tr.top - 2 || (clientY <= tr.bottom + 2 && clientX < tr.left + tr.width / 2)) {
                beforeKey = tel.dataset.tileKey ?? null
                anchorEl = tel
                break
              }
              anchorEl = tel
            }
            if (anchorEl) {
              const cr = container.getBoundingClientRect()
              const tr = anchorEl.getBoundingClientRect()
              const top = Math.max(tr.top + 2, scrollRect.top)
              const bottom = Math.min(tr.bottom - 2, scrollRect.bottom)
              if (bottom > top) {
                marker = {
                  left: (beforeKey ? tr.left - 4 : tr.right) - cr.left,
                  top: top - cr.top,
                  height: bottom - top,
                }
              }
            }
          }
          break
        }
      }
    }

    const acceptsBlank = inside && matchedGroup === null && mode === 'collect'
    const feedback = matchedGroup
      ? formatTemplate(texts.dropInGroupTemplate, matchedGroup.name)
      : acceptsBlank
        ? texts.releaseToCollect
        : mode === 'reorder' && !inside && !organizing
          ? texts.releaseToRestore
          : texts.releaseToCancel

    setHoveredGroupId(matchedGroup?.id ?? null)
    setInsertionLine(marker)
    setShowDropHighlight(acceptsBlank)

    const reportKey = `${matchedGroup?.id ?? ''}|${beforeKey ?? ''}|${acceptsBlank ? 1 : 0}|${feedback}`
    if (reportKey !== lastReportRef.current) {
      lastReportRef.current = reportKey
      sendToHost({
        type: 'dragSlotReport',
        groupId: matchedGroup?.id ?? null,
        beforeKey,
        acceptsBlank,
        feedback,
      })
    }
  }, [dragFrame, groups, organizing, texts])

  // Cancel group drag cleanly on Escape or view/group changes.
  const cancelGroupDrag = useCallback(() => {
    if (!groupDragRef.current) return
    const wasLifted = groupDragRef.current.lifted
    setGroupDrag(null)
    onLocalStatusChange(null)
    if (wasLifted) {
      sendToHost({ type: 'groupDragState', active: false })
    }
  }, [onLocalStatusChange])

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && groupDragRef.current) {
        e.preventDefault()
        e.stopPropagation()
        cancelGroupDrag()
      }
    }
    window.addEventListener('keydown', onKeyDown, true)
    return () => window.removeEventListener('keydown', onKeyDown, true)
  }, [cancelGroupDrag])

  // Pointer listeners during active custom-group drag.
  useEffect(() => {
    if (!groupDrag) return

    const computeDestination = (drag: GroupDragState, clientY: number): number => {
      const scroll = scrollRef.current
      if (!scroll) return -1
      const sr = scroll.getBoundingClientRect()
      if (clientY < sr.top - 24 || clientY > sr.bottom + 24) return -1
      const midpoint = clientY - drag.grabY + drag.cardHeight / 2
      let slot = 1
      for (const g of groups) {
        if (g.isDefault || g.id === drag.groupId) continue
        const el = scroll.querySelector<HTMLElement>(`[data-group-slot-id="${CSS.escape(g.id)}"]`)
        if (!el) continue
        const rect = el.getBoundingClientRect()
        if (midpoint < rect.top + rect.height / 2) return slot
        slot++
      }
      return slot
    }

    const onMove = (e: PointerEvent) => {
      const drag = groupDragRef.current
      if (!drag || e.pointerId !== drag.pointerId) return
      const scroll = scrollRef.current
      const container = containerRef.current
      if (!scroll || !container) return

      const lifted = drag.lifted || Math.abs(e.clientY - drag.startY) >= 8
      if (!lifted) return

      if (!drag.lifted) {
        sendToHost({ type: 'groupDragState', active: true })
      }

      const sr = scroll.getBoundingClientRect()
      if (e.clientY < sr.top + 18 && scroll.scrollTop > 0) {
        scroll.scrollTop = Math.max(0, scroll.scrollTop - 8)
      } else if (e.clientY > sr.bottom - 18 && scroll.scrollTop < scroll.scrollHeight - scroll.clientHeight) {
        scroll.scrollTop = Math.min(scroll.scrollHeight - scroll.clientHeight, scroll.scrollTop + 8)
      }

      const cr = container.getBoundingClientRect()
      const destination = computeDestination(drag, e.clientY)
      const status =
        destination <= 0
          ? texts.releaseToCancel
          : destination === drag.groupIndex
            ? texts.releaseToKeep
            : texts.releaseToMoveGroup
      onLocalStatusChange(status)

      setGroupDrag({
        ...drag,
        lifted: true,
        currentTop: e.clientY - drag.grabY - cr.top,
        destination,
      })
    }

    const onUp = (e: PointerEvent) => {
      const drag = groupDragRef.current
      if (!drag || e.pointerId !== drag.pointerId) return
      const destination = drag.lifted ? computeDestination(drag, e.clientY) : -1
      setGroupDrag(null)
      onLocalStatusChange(null)
      if (drag.lifted) {
        sendToHost({ type: 'groupDragState', active: false })
        if (destination > 0 && destination !== drag.groupIndex) {
          sendToHost({ type: 'groupMove', groupId: drag.groupId, destination })
        }
      }
    }

    const onCancel = (e: PointerEvent) => {
      if (groupDragRef.current && e.pointerId === groupDragRef.current.pointerId) {
        cancelGroupDrag()
      }
    }

    window.addEventListener('pointermove', onMove, true)
    window.addEventListener('pointerup', onUp, true)
    window.addEventListener('pointercancel', onCancel, true)
    return () => {
      window.removeEventListener('pointermove', onMove, true)
      window.removeEventListener('pointerup', onUp, true)
      window.removeEventListener('pointercancel', onCancel, true)
    }
  }, [groupDrag !== null, groups, texts, onLocalStatusChange, cancelGroupDrag])

  const startGroupDrag = (e: React.PointerEvent, group: BoxGroupDto) => {
    if (group.isDefault || groups.length <= 2) return
    if (e.pointerType === 'mouse' && e.button !== 0) return
    if (dragFrame?.active) return
    const scroll = scrollRef.current
    const container = containerRef.current
    if (!scroll || !container) return
    const cardEl = scroll.querySelector<HTMLElement>(`[data-group-card-id="${CSS.escape(group.id)}"]`)
    if (!cardEl) return

    const cr = container.getBoundingClientRect()
    const cardRect = cardEl.getBoundingClientRect()
    const cardTops = new Map<string, { index: number; top: number; height: number }>()
    for (const g of groups) {
      const slotEl = scroll.querySelector<HTMLElement>(`[data-group-slot-id="${CSS.escape(g.id)}"]`)
      if (slotEl) {
        const sr = slotEl.getBoundingClientRect()
        cardTops.set(g.id, { index: g.index, top: sr.top, height: sr.height })
      }
    }

    e.preventDefault()
    setGroupDrag({
      groupId: group.id,
      groupIndex: group.index,
      pointerId: e.pointerId,
      startY: e.clientY,
      grabY: e.clientY - cardRect.top,
      cardHeight: cardRect.height,
      cardWidth: cardRect.width,
      cardLeft: cardRect.left - cr.left,
      currentTop: cardRect.top - cr.top,
      lifted: false,
      destination: group.index,
      cardTops,
    })
  }

  const getSiblingOffset = (group: BoxGroupDto): number => {
    if (!groupDrag || !groupDrag.lifted || group.id === groupDrag.groupId || groupDrag.destination <= 0) {
      return 0
    }
    const dist = groupDrag.cardHeight + GROUP_SPACING
    const dest = groupDrag.destination
    if (group.index >= dest && group.index < groupDrag.groupIndex) return dist
    if (group.index > groupDrag.groupIndex && group.index <= dest) return -dist
    return 0
  }

  const computeGroupDropLineTop = (): number | null => {
    if (!groupDrag || !groupDrag.lifted || groupDrag.destination <= 0 || groupDrag.destination === groupDrag.groupIndex) {
      return null
    }
    const scroll = scrollRef.current
    const container = containerRef.current
    if (!scroll || !container) return null
    const targetGroup = groups.find((g) => g.index === groupDrag.destination)
    if (!targetGroup) return null
    const slotEl = scroll.querySelector<HTMLElement>(`[data-group-slot-id="${CSS.escape(targetGroup.id)}"]`)
    if (!slotEl) return null
    const cr = container.getBoundingClientRect()
    const sr = scroll.getBoundingClientRect()
    const tr = slotEl.getBoundingClientRect()
    const rawY =
      tr.top + (groupDrag.destination > groupDrag.groupIndex ? tr.height - groupDrag.cardHeight : 0) - 4
    const clamped = Math.max(sr.top, Math.min(sr.bottom - 3, rawY))
    return clamped - cr.top
  }

  const renderTile = (tile: BoxTileDto, group: BoxGroupDto, tileIndex: number) => {
    const iconUrl = getCachedIconUrl(tile.itemKey) ?? getCachedIconUrl(tile.key)
    const isExternalDragging = !!dragFrame?.active

    const tileButton = (
      <button
        key={tile.key}
        type="button"
        data-tile-key={tile.key}
        data-item-key={tile.itemKey}
        aria-label={tile.label}
        title={isExternalDragging ? undefined : tile.label}
        style={{ width: tileWidth, height: tileHeight, margin: 2 }}
        className="group/tile relative flex flex-col items-center justify-center rounded-[10px] border border-transparent bg-transparent p-0 text-neutral-900 transition-colors duration-150 hover:border-black/[0.08] hover:bg-white/65 focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-blue-500 active:scale-[0.96] dark:text-neutral-100 dark:hover:border-white/[0.14] dark:hover:bg-white/[0.12]"
        onContextMenu={(e) => {
          e.preventDefault()
          if (organizing) {
            setOpenTileMenuKey(tile.key)
          }
        }}
        onPointerDown={(e) => {
          if (organizing) {
            if (e.button === 0) {
              tilePressOriginRef.current = { x: e.clientX, y: e.clientY }
              tilePressedPointerRef.current = e.pointerId
              tileDraggedRef.current = false
              sendToHost({
                type: 'tilePointerDown',
                itemKey: tile.itemKey,
                right: false,
                clientX: e.clientX,
                clientY: e.clientY,
              })
            }
            return
          }
          if (e.button !== 0 && e.button !== 2) return
          tilePressedPointerRef.current = e.pointerId
          sendToHost({
            type: 'tilePointerDown',
            itemKey: tile.itemKey,
            right: e.button === 2,
            clientX: e.clientX,
            clientY: e.clientY,
          })
        }}
        onClick={(e) => {
          if (!organizing) return
          const origin = tilePressOriginRef.current
          tilePressOriginRef.current = null
          if (origin && Math.abs(e.clientX - origin.x) + Math.abs(e.clientY - origin.y) >= 12) {
            tileDraggedRef.current = true
            e.preventDefault()
          }
        }}
        onKeyDown={(e) => {
          if (organizing) return
          if (e.key !== 'Enter' && e.key !== ' ') return
          e.preventDefault()
          if (e.repeat) return
          const rect = e.currentTarget.getBoundingClientRect()
          sendToHost({
            type: 'tileKeyActivate',
            itemKey: tile.itemKey,
            centerX: rect.left + rect.width / 2,
            centerY: rect.top + rect.height / 2,
          })
        }}
      >
        {iconUrl ? (
          <img
            data-tile-icon
            src={iconUrl}
            alt=""
            draggable={false}
            style={{ width: iconSize, height: iconSize }}
            className="shrink-0 object-contain"
          />
        ) : (
          <span
            data-tile-icon
            style={{ width: iconSize, height: iconSize }}
            className="shrink-0 rounded-[4px] bg-black/10 dark:bg-white/15"
          />
        )}
        {appearance.showBoxIconNames && (
          <span
            data-tile-caption
            style={{ width: tileWidth - 8 }}
            className="mt-1 truncate text-center text-[11px] leading-[14px] text-neutral-800 dark:text-neutral-200"
          >
            {tile.label}
          </span>
        )}
      </button>
    )

    if (!organizing) return tileButton

    const canMoveEarlier = tileIndex > 0
    const canMoveLater = tileIndex < group.tiles.length - 1
    const earlierKey = canMoveEarlier ? group.tiles[tileIndex - 1].key : null
    const laterKey = tileIndex + 2 < group.tiles.length ? group.tiles[tileIndex + 2].key : null

    return (
      <GlassMenu
        key={tile.key}
        tempo="quick"
        open={openTileMenuKey === tile.key}
        onOpenChange={(open) => {
          if (open && tileDraggedRef.current) {
            tileDraggedRef.current = false
            return
          }
          setOpenTileMenuKey(open ? tile.key : null)
        }}
      >
        <GlassMenuTrigger asChild>{tileButton}</GlassMenuTrigger>
        <GlassMenuContent side="bottom" align="start" sideOffset={6}>
          <GlassMenuItem
            disabled={!canMoveEarlier}
            onSelect={() => {
              if (canMoveEarlier) {
                sendToHost({ type: 'tileMove', itemKey: tile.itemKey, groupId: group.id, beforeKey: earlierKey })
              }
            }}
          >
            <ChevronLeft size={14} className="mr-1.5 opacity-75" />
            {texts.moveEarlier}
          </GlassMenuItem>
          <GlassMenuItem
            disabled={!canMoveLater}
            onSelect={() => {
              if (canMoveLater) {
                sendToHost({ type: 'tileMove', itemKey: tile.itemKey, groupId: group.id, beforeKey: laterKey })
              }
            }}
          >
            <ChevronRight size={14} className="mr-1.5 opacity-75" />
            {texts.moveLater}
          </GlassMenuItem>
          <GlassMenuSeparator />
          <GlassMenuSub>
            <GlassMenuSubTrigger>
              <FolderInput size={14} className="mr-1.5 opacity-75" />
              {texts.moveToGroup}
            </GlassMenuSubTrigger>
            <GlassMenuSubContent>
              {groups.map((targetGroup) => (
                <GlassMenuItem
                  key={targetGroup.id}
                  disabled={targetGroup.id === group.id}
                  onSelect={() =>
                    sendToHost({
                      type: 'tileMove',
                      itemKey: tile.itemKey,
                      groupId: targetGroup.id,
                      beforeKey: null,
                    })
                  }
                >
                  {targetGroup.rawName}
                </GlassMenuItem>
              ))}
            </GlassMenuSubContent>
          </GlassMenuSub>
        </GlassMenuContent>
      </GlassMenu>
    )
  }

  const renderGroupCardInner = (group: BoxGroupDto, isFloating = false) => {
    const isDropHighlighted = hoveredGroupId === group.id
    const titleLabel = `${group.name}  ·  ${group.tiles.length}`

    return (
      <div
        data-group-card-id={isFloating ? undefined : group.id}
        className={`rounded-[20px] border p-2.5 transition-colors duration-150 ${
          isFloating
            ? 'border-blue-500/80 bg-white/85 shadow-xl backdrop-blur-md dark:border-blue-400/80 dark:bg-neutral-900/85'
            : isDropHighlighted
              ? 'border-blue-500 bg-blue-500/[0.06] dark:border-blue-400 dark:bg-blue-400/[0.09]'
              : 'border-black/[0.08] bg-white/58 dark:border-white/[0.11] dark:bg-white/[0.06]'
        }`}
      >
        <div className="mb-2 flex items-center justify-between gap-2">
          {!group.isDefault ? (
            <div
              data-group-handle
              onPointerDown={(e) => startGroupDrag(e, group)}
              className="flex min-h-[24px] min-w-0 flex-1 cursor-grab items-center gap-1.5 pl-1 active:cursor-grabbing"
            >
              <GripDots />
              <span className="truncate whitespace-pre text-[12px] font-semibold text-neutral-800 dark:text-neutral-100">
                {titleLabel}
              </span>
            </div>
          ) : (
            <span className="truncate whitespace-pre pl-1 text-[12px] font-semibold text-neutral-800 dark:text-neutral-100">
              {titleLabel}
            </span>
          )}

          {organizing && !group.isDefault && !isFloating && (
            <GlassMenu tempo="quick">
              <GlassMenuTrigger asChild>
                <button
                  type="button"
                  aria-label={formatTemplate(texts.groupActionsTemplate, group.rawName)}
                  title={texts.groupMenuHint}
                  className="flex size-7 shrink-0 items-center justify-center rounded-full text-neutral-600 transition-colors hover:bg-black/[0.06] hover:text-neutral-900 dark:text-neutral-300 dark:hover:bg-white/[0.1] dark:hover:text-white"
                >
                  <MoreHorizontal size={16} />
                </button>
              </GlassMenuTrigger>
              <GlassMenuContent side="bottom" align="end" sideOffset={6}>
                <GlassMenuItem
                  disabled={!group.canMoveUp}
                  onSelect={() => sendToHost({ type: 'groupMove', groupId: group.id, destination: group.index - 1 })}
                >
                  <ArrowUp size={14} className="mr-1.5 opacity-75" />
                  {texts.moveGroupUp}
                </GlassMenuItem>
                <GlassMenuItem
                  disabled={!group.canMoveDown}
                  onSelect={() => sendToHost({ type: 'groupMove', groupId: group.id, destination: group.index + 1 })}
                >
                  <ArrowDown size={14} className="mr-1.5 opacity-75" />
                  {texts.moveGroupDown}
                </GlassMenuItem>
                <GlassMenuSeparator />
                <GlassMenuItem
                  onSelect={() =>
                    setEditor({
                      open: true,
                      mode: 'rename',
                      initialName: group.rawName,
                      groupId: group.id,
                    })
                  }
                >
                  <Pencil size={14} className="mr-1.5 opacity-75" />
                  {texts.rename}
                </GlassMenuItem>
                <GlassMenuItem
                  destructive
                  onSelect={() => sendToHost({ type: 'groupDissolve', groupId: group.id })}
                >
                  <Trash2 size={14} className="mr-1.5 opacity-75" />
                  {texts.dissolveGroup}
                </GlassMenuItem>
              </GlassMenuContent>
            </GlassMenu>
          )}
        </div>

        <div
          className="flex flex-wrap items-start"
          style={{ minHeight: organizing ? tileHeight + 4 : 0 }}
        >
          {group.tiles.map((tile, idx) => renderTile(tile, group, idx))}
        </div>

        {group.tiles.length === 0 && (
          <p className="px-1 pb-1 text-[12px] text-neutral-500 dark:text-neutral-400">
            {texts.groupDropHint}
          </p>
        )}
      </div>
    )
  }

  const countLabel =
    totalBoxedCount === 1
      ? texts.oneIcon
      : formatTemplate(texts.iconCountTemplate, totalBoxedCount)

  const liftedGroup = groupDrag?.lifted ? groups.find((g) => g.id === groupDrag.groupId) ?? null : null
  const groupDropLineTop = computeGroupDropLineTop()

  return (
    <div ref={containerRef} className="relative flex min-h-0 flex-1 flex-col gap-2">
      {/* Section Header */}
      <div className="flex min-h-[28px] items-center justify-between gap-2">
        <span className="text-[12px] font-medium text-neutral-600 dark:text-neutral-400">
          {countLabel}
        </span>
        {organizing && (
          <GlassButton
            size="sm"
            material="clear"
            tempo="quick"
            onClick={() => setEditor({ open: true, mode: 'create', initialName: '' })}
          >
            {texts.newGroupButton}
          </GlassButton>
        )}
      </div>

      {/* Scrollable Box Content */}
      <div className="relative min-h-0 flex-1">
        {showDropHighlight && (
          <div
            aria-hidden
            className="pointer-events-none absolute inset-0 z-20 rounded-[18px] border-2 border-blue-500/90 bg-blue-500/[0.04]"
          />
        )}

        <div
          ref={scrollRef}
          data-scroll-container
          className="traybox-scroll h-full overflow-y-auto overflow-x-hidden pr-0.5"
        >
          {groups.length === 0 && !organizing ? (
            <div className="flex h-full min-h-[160px] flex-col items-center justify-center gap-1.5 text-center">
              <FolderOpen size={26} strokeWidth={1.6} className="text-neutral-400 dark:text-neutral-500" />
              <p className="text-[14px] font-semibold text-neutral-800 dark:text-neutral-100">
                {texts.emptyBox}
              </p>
              <p className="max-w-[240px] text-[12px] text-neutral-500 dark:text-neutral-400">
                {texts.emptyBoxHint}
              </p>
            </div>
          ) : (
            <div className="flex flex-col pb-1" style={{ gap: GROUP_SPACING }}>
              {groups.map((group) => {
                const isLiftedSource = !!groupDrag?.lifted && groupDrag.groupId === group.id
                const siblingOffset = getSiblingOffset(group)
                return (
                  <div
                    key={group.id}
                    data-group-slot-id={group.id}
                    style={{
                      minHeight: isLiftedSource ? groupDrag.cardHeight : undefined,
                      transform: siblingOffset ? `translateY(${siblingOffset}px)` : undefined,
                      transition: appearance.animationsEnabled
                        ? 'transform 160ms cubic-bezier(0.22, 1, 0.36, 1)'
                        : 'none',
                    }}
                  >
                    {!isLiftedSource && renderGroupCardInner(group, false)}
                  </div>
                )
              })}
            </div>
          )}
        </div>
      </div>

      {/* Floating Lifted Group Card Layer */}
      {liftedGroup && groupDrag && (
        <div
          aria-hidden
          className="pointer-events-none absolute z-30"
          style={{
            left: groupDrag.cardLeft,
            top: groupDrag.currentTop,
            width: groupDrag.cardWidth,
          }}
        >
          {renderGroupCardInner(liftedGroup, true)}
        </div>
      )}

      {/* Horizontal Group Drop Insertion Marker */}
      {groupDropLineTop !== null && (
        <div
          aria-hidden
          className="pointer-events-none absolute right-2 left-2 z-20 h-[3px] rounded-full bg-blue-500 shadow-[0_0_8px_rgba(59,130,246,0.6)]"
          style={{ top: groupDropLineTop }}
        />
      )}

      {/* Vertical Tile Drop Insertion Marker */}
      {insertionLine && (
        <div
          aria-hidden
          className="pointer-events-none absolute z-30 w-[4px] rounded-full bg-blue-500 shadow-[0_0_8px_rgba(59,130,246,0.65)]"
          style={{
            left: insertionLine.left,
            top: insertionLine.top,
            height: insertionLine.height,
          }}
        />
      )}

      {/* New / Rename Group Liquid Glass Dialog */}
      <GroupEditorDialog
        open={editor.open}
        mode={editor.mode}
        initialName={editor.initialName}
        groupId={editor.groupId}
        texts={texts}
        serverError={snapshot.groupEditorError ?? null}
        closedRequestId={snapshot.groupEditorClosed}
        onClose={() => setEditor((prev) => ({ ...prev, open: false }))}
      />
    </div>
  )
}
