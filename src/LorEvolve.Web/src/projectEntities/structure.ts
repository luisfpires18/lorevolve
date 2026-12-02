import { apiFetch } from '../lib/api'
import type { CanonStatusValue, FieldImageRef } from '../lore/types'
import type { ProjectStructureTree } from './structureTree'

export * from './structureTree'

export type ProjectNodeDetail = {
  id: string
  parentId: string | null
  level: string
  title: string | null
  summary: string | null
  body: string | null
  sortOrder: number
  createdAt: string
  updatedAt: string
  version: number
  canonStatus: CanonStatusValue
  /** A panel's script (#295); null on every other level. */
  dialogue: string | null
  caption: string | null
  sfx: string | null
  notes: string | null
  image: FieldImageRef | null
  /** The lore entry it names (#665); its name is null once that entry is no longer live. */
  canonEntityId: string | null
  canonEntityName: string | null
}

export type ProjectNodeInput = {
  level: string
  parentId: string | null
  title?: string | null
  summary?: string | null
  body?: string | null
  place?: number | null
  /** The Beat a story node hangs under (#616); absent for a project node. */
  beatId?: string | null
}

export type ProjectNodeUpdate = {
  title: string | null
  summary: string | null
  body: string | null
  expectedVersion: number | null
  dialogue?: string | null
  caption?: string | null
  sfx?: string | null
  notes?: string | null
  /** Omitted keeps the node's status (#598). */
  canonStatus?: CanonStatusValue
  /** Replaced like the text (#665): null clears the lore link. */
  canonEntityId: string | null
}

/** The code on the 409 a node save gets when it was saved somewhere else after it was opened here. */
export const NODE_CHANGED = 'project_node_changed'

const base = (projectId: string) => `/api/projects/${projectId}/structure`

export function getStructure(projectId: string, signal?: AbortSignal) {
  return apiFetch<ProjectStructureTree>(base(projectId), { signal })
}

export function getNode(projectId: string, nodeId: string, signal?: AbortSignal) {
  return apiFetch<ProjectNodeDetail>(`${base(projectId)}/${nodeId}`, { signal })
}

export function createNode(projectId: string, input: ProjectNodeInput) {
  return apiFetch<ProjectNodeDetail>(base(projectId), {
    method: 'POST',
    body: JSON.stringify(input),
  })
}

export function saveNode(projectId: string, nodeId: string, input: ProjectNodeUpdate) {
  return apiFetch<ProjectNodeDetail>(`${base(projectId)}/${nodeId}`, {
    method: 'PUT',
    body: JSON.stringify(input),
  })
}

export function deleteNode(projectId: string, nodeId: string) {
  return apiFetch<void>(`${base(projectId)}/${nodeId}`, { method: 'DELETE' })
}

export function moveNode(
  projectId: string,
  nodeId: string,
  input: { place: number; parentId: string | null; beatId?: string | null },
) {
  return apiFetch<void>(`${base(projectId)}/${nodeId}/move`, {
    method: 'POST',
    body: JSON.stringify(input),
  })
}

/** The script fields a panel holds besides its visual description (`body`), in the order they are written. */
export const PANEL_SCRIPT = ['dialogue', 'caption', 'sfx', 'notes'] as const

export type PanelScript = Record<(typeof PANEL_SCRIPT)[number], string>

export const scriptOf = (node: ProjectNodeDetail): PanelScript => ({
  dialogue: node.dialogue ?? '',
  caption: node.caption ?? '',
  sfx: node.sfx ?? '',
  notes: node.notes ?? '',
})
