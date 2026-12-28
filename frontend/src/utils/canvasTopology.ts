import {
  Box,
  createBindingId,
  createShapeId,
  type Editor,
  type TLArrowBinding,
  type TLArrowShape,
  type TLDrawShape,
  type TLGeoShape,
  type TLShapeId,
  getArrowBindings,
  renderPlaintextFromRichText,
  toRichText,
} from 'tldraw'
import type {
  CanvasImagesPayload,
  CanvasPatchOp,
  ColorCluster,
  ColorLayer,
  EdgeRelation,
  NodeKind,
  TopologyEdge,
  TopologyNode,
  TopologyPayload,
} from '../types/protocol'

const COLOR_ROLE_MAP: Record<string, string> = {
  black: 'service_or_logic',
  blue: 'database_or_schema',
  green: 'async_or_external',
  red: 'focus_or_annotation',
}

export function extractTopology(editor: Editor): TopologyPayload {
  const shapes = editor.getCurrentPageShapes()
  const nodes: TopologyNode[] = []
  const edges: TopologyEdge[] = []

  for (const shape of shapes) {
    if (shape.type === 'geo') {
      const geo = shape as TLGeoShape
      const bounds = editor.getShapePageBounds(geo.id)
      const kind: NodeKind = geo.props.color === 'blue' ? 'storage' : 'service'
      const label = renderPlaintextFromRichText(editor, geo.props.richText).trim()

      nodes.push({
        id: geo.id,
        kind,
        label,
        x: bounds?.x ?? geo.x,
        y: bounds?.y ?? geo.y,
        width: bounds?.width ?? geo.props.w,
        height: bounds?.height ?? geo.props.h,
      })
    } else if (shape.type === 'arrow') {
      const arrow = shape as TLArrowShape
      const bindings = getArrowBindings(editor, arrow)
      const relation: EdgeRelation = arrow.props.dash === 'dashed' ? 'async' : 'sync'
      const label = renderPlaintextFromRichText(editor, arrow.props.richText).trim()

      edges.push({
        id: arrow.id,
        sourceId: bindings.start?.toId ?? null,
        targetId: bindings.end?.toId ?? null,
        relation,
        label,
      })
    }
  }

  return { nodes, edges }
}

interface StrokeEntry {
  id: TLShapeId
  color: string
  bounds: Box
}

export function extractColorLayers(editor: Editor): {
  colorLayers: ColorLayer[]
  redFocusBounds: Box | null
  redClusterHits: string[]
} {
  const shapes = editor.getCurrentPageShapes()
  const strokesByColor = new Map<string, StrokeEntry[]>()
  const geoEntries: Array<{ id: string; bounds: Box }> = []

  for (const shape of shapes) {
    if (shape.type === 'geo') {
      const b = editor.getShapePageBounds(shape.id)
      if (b) geoEntries.push({ id: shape.id, bounds: b })
      continue
    }

    if (shape.type !== 'draw') continue
    const draw = shape as TLDrawShape
    const bounds = editor.getShapePageBounds(draw.id)
    if (!bounds) continue

    const color = draw.props.color || 'black'
    const list = strokesByColor.get(color) ?? []
    list.push({ id: draw.id, color, bounds })
    strokesByColor.set(color, list)
  }

  const clusterList: Array<{ cluster: ColorCluster; box: Box }> = []
  const paddingPx = 36

  for (const [color, entries] of strokesByColor.entries()) {
    const visited = new Array<boolean>(entries.length).fill(false)
    let groupIndex = 0

    for (let i = 0; i < entries.length; i++) {
      if (visited[i]) continue
      visited[i] = true
      const queue = [i]
      const members: StrokeEntry[] = []

      while (queue.length > 0) {
        const curIdx = queue.shift()!
        const cur = entries[curIdx]
        members.push(cur)
        const curExpanded = cur.bounds.clone().expandBy(paddingPx)

        for (let j = 0; j < entries.length; j++) {
          if (visited[j]) continue
          const otherExpanded = entries[j].bounds.clone().expandBy(paddingPx)
          if (curExpanded.collides(otherExpanded)) {
            visited[j] = true
            queue.push(j)
          }
        }
      }

      groupIndex += 1
      let minX = Infinity
      let minY = Infinity
      let maxX = -Infinity
      let maxY = -Infinity

      for (const m of members) {
        minX = Math.min(minX, m.bounds.minX)
        minY = Math.min(minY, m.bounds.minY)
        maxX = Math.max(maxX, m.bounds.maxX)
        maxY = Math.max(maxY, m.bounds.maxY)
      }

      const unionBox = new Box(minX, minY, maxX - minX, maxY - minY)
      const overlapsNodeIds = geoEntries
        .filter((g) => unionBox.collides(g.bounds))
        .map((g) => g.id)

      clusterList.push({
        cluster: {
          clusterId: `cluster:${color}:${groupIndex}`,
          color,
          semanticRole: COLOR_ROLE_MAP[color] ?? 'freehand_note',
          bounds: {
            x: unionBox.x,
            y: unionBox.y,
            width: unionBox.width,
            height: unionBox.height,
          },
          strokeCount: members.length,
          overlapsNodeIds,
          overlapsClusterIds: [],
        },
        box: unionBox,
      })
    }
  }

  // Compute cross-layer overlaps (especially red focus clusters overlapping black/blue/green clusters)
  const redClusterHits = new Set<string>()
  let redFocusBounds: Box | null = null

  for (let i = 0; i < clusterList.length; i++) {
    const a = clusterList[i]
    for (let j = 0; j < clusterList.length; j++) {
      if (i === j) continue
      const b = clusterList[j]
      if (a.cluster.color !== b.cluster.color && a.box.collides(b.box)) {
        a.cluster.overlapsClusterIds.push(b.cluster.clusterId)
        if (a.cluster.color === 'red') {
          redClusterHits.add(b.cluster.clusterId)
        }
      }
    }

    if (a.cluster.color === 'red') {
      for (const nid of a.cluster.overlapsNodeIds) {
        redClusterHits.add(nid)
      }
      if (!redFocusBounds) {
        redFocusBounds = a.box.clone()
      } else {
        redFocusBounds = Box.From({
          x: Math.min(redFocusBounds.minX, a.box.minX),
          y: Math.min(redFocusBounds.minY, a.box.minY),
          w:
            Math.max(redFocusBounds.maxX, a.box.maxX) -
            Math.min(redFocusBounds.minX, a.box.minX),
          h:
            Math.max(redFocusBounds.maxY, a.box.maxY) -
            Math.min(redFocusBounds.minY, a.box.minY),
        })
      }
    }
  }

  const groupedByColor = new Map<string, ColorCluster[]>()
  for (const { cluster } of clusterList) {
    const list = groupedByColor.get(cluster.color) ?? []
    list.push(cluster)
    groupedByColor.set(cluster.color, list)
  }

  const colorLayers: ColorLayer[] = Array.from(groupedByColor.entries()).map(
    ([color, clusters]) => ({
      color,
      semanticRole: COLOR_ROLE_MAP[color] ?? 'freehand_note',
      clusters,
    }),
  )

  return {
    colorLayers,
    redFocusBounds,
    redClusterHits: Array.from(redClusterHits),
  }
}

export async function captureCanvasImages(
  editor: Editor,
  redFocusBounds: Box | null,
  allowFocusCrop = true,
): Promise<CanvasImagesPayload> {
  const shapes = editor.getCurrentPageShapes()
  if (shapes.length === 0) {
    return {}
  }

  const pageBounds = editor.getCurrentPageBounds()
  const maxDim = pageBounds ? Math.max(pageBounds.width, pageBounds.height) : 0
  const scale = maxDim > 1280 ? 1280 / maxDim : 1

  const fullResult = await editor.toImageDataUrl(shapes, {
    format: 'png',
    background: true,
    pixelRatio: 1,
    scale,
    padding: 24,
  })

  let focusCropDataUrl: string | undefined
  if (allowFocusCrop && redFocusBounds && pageBounds) {
    const focusArea = redFocusBounds.width * redFocusBounds.height
    const totalArea = Math.max(1, pageBounds.width * pageBounds.height)

    // Only attach zoomed crop if red-pen focus covers a sub-region (< 75% of full canvas)
    if (focusArea / totalArea < 0.75) {
      const cropBounds = redFocusBounds.clone().expandBy(48)
      const cropMax = Math.max(cropBounds.width, cropBounds.height)
      const cropScale = cropMax > 0 && cropMax < 700 ? Math.min(2, 700 / cropMax) : 1

      const cropResult = await editor.toImageDataUrl(shapes, {
        format: 'png',
        background: true,
        pixelRatio: 1,
        scale: cropScale,
        bounds: cropBounds,
      })
      focusCropDataUrl = cropResult.url
    }
  }

  return {
    fullImageDataUrl: fullResult.url,
    focusCropDataUrl,
  }
}

export function computeRedPenIntersections(
  editor: Editor,
  drawShapeId: TLShapeId,
): string[] {
  const drawBounds = editor.getShapePageBounds(drawShapeId)
  if (!drawBounds) {
    return []
  }

  const hitIds: string[] = []
  for (const shape of editor.getCurrentPageShapes()) {
    if (shape.type !== 'geo') {
      continue
    }

    const nodeBounds = editor.getShapePageBounds(shape.id)
    if (!nodeBounds) {
      continue
    }

    if (drawBounds.collides(nodeBounds)) {
      hitIds.push(shape.id)
    }
  }

  return hitIds
}

function resolveNodeId(
  editor: Editor,
  refOrId: string | undefined,
  refMap: Map<string, TLShapeId>,
): TLShapeId | undefined {
  if (!refOrId) return undefined
  const mapped = refMap.get(refOrId)
  if (mapped) return mapped

  const direct = editor.getShape(refOrId as TLShapeId)
  if (direct) return direct.id

  const lower = refOrId.trim().toLowerCase()
  for (const shape of editor.getCurrentPageShapes()) {
    if (shape.type === 'geo') {
      const geo = shape as TLGeoShape
      const text = renderPlaintextFromRichText(editor, geo.props.richText)
        .trim()
        .toLowerCase()
      if (text && text === lower) {
        return geo.id
      }
    }
  }
  return undefined
}

export function applyCanvasPatches(
  editor: Editor,
  patches: CanvasPatchOp[],
): CanvasPatchOp[] {
  const applied: CanvasPatchOp[] = []
  const refMap = new Map<string, TLShapeId>()

  editor.run(() => {
    const viewport = editor.getViewportPageBounds()
    let autoOffsetIdx = 0

    // Pass 0: clear canvas first if requested
    for (const patch of patches) {
      if (patch.op === 'clear_canvas') {
        const ids = Array.from(editor.getCurrentPageShapeIds())
        if (ids.length > 0) {
          editor.deleteShapes(ids)
        }
        applied.push(patch)
      }
    }

    // Pass 1: create nodes, update labels, add annotations
    for (const patch of patches) {
      if (patch.op === 'create_node') {
        const shapeId = createShapeId()
        const width = patch.width ?? 160
        const height = patch.height ?? 72
        const x =
          patch.x ??
          Math.round(viewport.minX + 80 + (autoOffsetIdx % 3) * 220)
        const y =
          patch.y ??
          Math.round(viewport.minY + 100 + Math.floor(autoOffsetIdx / 3) * 140)
        autoOffsetIdx += 1

        editor.createShape<TLGeoShape>({
          id: shapeId,
          type: 'geo',
          x,
          y,
          props: {
            geo: 'rectangle',
            color: patch.kind === 'storage' ? 'blue' : 'black',
            dash: 'solid',
            w: width,
            h: height,
            richText: toRichText(patch.label || (patch.kind === 'storage' ? 'Storage' : 'Service')),
          },
        })

        if (patch.refId) refMap.set(patch.refId, shapeId)
        if (patch.shapeId) refMap.set(patch.shapeId, shapeId)
        if (patch.label) refMap.set(patch.label, shapeId)

        applied.push({ ...patch, shapeId })
        continue
      }

      if (patch.op === 'add_annotation') {
        if (!patch.label || patch.x === undefined || patch.y === undefined) {
          continue
        }

        const shapeId = createShapeId()
        editor.createShape<TLGeoShape>({
          id: shapeId,
          type: 'geo',
          x: patch.x,
          y: patch.y,
          props: {
            geo: 'rectangle',
            color: 'violet',
            dash: 'dashed',
            w: Math.min(280, Math.max(150, patch.label.length * 10)),
            h: 44,
            richText: toRichText(patch.label),
          },
        })
        applied.push({ ...patch, shapeId })
        continue
      }

      if (patch.op === 'update_label' && patch.shapeId) {
        const targetId = resolveNodeId(editor, patch.shapeId, refMap)
        if (!targetId) continue
        const shape = editor.getShape(targetId)
        if (!shape) continue

        if (shape.type === 'geo') {
          editor.updateShape<TLGeoShape>({
            id: shape.id,
            type: 'geo',
            props: {
              richText: toRichText(patch.label),
            },
          })
          applied.push({ ...patch, shapeId: shape.id })
        } else if (shape.type === 'arrow') {
          editor.updateShape<TLArrowShape>({
            id: shape.id,
            type: 'arrow',
            props: {
              richText: toRichText(patch.label),
            },
          })
          applied.push({ ...patch, shapeId: shape.id })
        }
      }
    }

    // Pass 2: create edges after all nodes exist
    for (const patch of patches) {
      if (patch.op !== 'create_edge') continue

      const srcId = resolveNodeId(editor, patch.sourceId, refMap)
      const dstId = resolveNodeId(editor, patch.targetId, refMap)
      if (!srcId || !dstId || srcId === dstId) continue

      const srcBounds = editor.getShapePageBounds(srcId)
      const dstBounds = editor.getShapePageBounds(dstId)
      if (!srcBounds || !dstBounds) continue

      const arrowId = createShapeId()
      editor.createShape<TLArrowShape>({
        id: arrowId,
        type: 'arrow',
        x: 0,
        y: 0,
        props: {
          color: 'black',
          dash: patch.relation === 'async' ? 'dashed' : 'solid',
          start: { x: srcBounds.midX, y: srcBounds.midY },
          end: { x: dstBounds.midX, y: dstBounds.midY },
          richText: toRichText(patch.label || ''),
        },
      })

      editor.createBinding<TLArrowBinding>({
        id: createBindingId(),
        type: 'arrow',
        fromId: arrowId,
        toId: srcId,
        props: {
          terminal: 'start',
          normalizedAnchor: { x: 0.5, y: 0.5 },
          isExact: false,
          isPrecise: false,
          snap: 'none',
        },
      })

      editor.createBinding<TLArrowBinding>({
        id: createBindingId(),
        type: 'arrow',
        fromId: arrowId,
        toId: dstId,
        props: {
          terminal: 'end',
          normalizedAnchor: { x: 0.5, y: 0.5 },
          isExact: false,
          isPrecise: false,
          snap: 'none',
        },
      })

      applied.push({ ...patch, shapeId: arrowId })
    }
  })

  return applied
}

export function extractHtmlFromResponse(raw: string): string | null {
  if (!raw || !raw.trim()) {
    return null
  }

  // Match complete ```html ... ``` fenced blocks (prefer the last one if multiple exist)
  const closedRegex = /```html\s*\r?\n([\s\S]*?)```/gi
  let match: RegExpExecArray | null
  let lastMatch: string | null = null
  while ((match = closedRegex.exec(raw)) !== null) {
    if (match[1]?.trim()) {
      lastMatch = match[1].trim()
    }
  }
  if (lastMatch) {
    return lastMatch
  }

  // Fallback: complete <!DOCTYPE html>...</html> or <html>...</html> document only
  const docMatch = raw.match(/(<!DOCTYPE\s+html[\s\S]*<\/html>|<html[\s\S]*<\/html>)/i)
  return docMatch ? docMatch[1].trim() : null
}
