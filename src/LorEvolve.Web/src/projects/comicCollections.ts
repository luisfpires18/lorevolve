import { apiFetch } from '../lib/api'
import { levelName } from '../projectEntities/levelRows'
import { levelNames, levelWord, nameOf } from '../projectEntities/levelWords'

/** A node of a Comic project a story arc or event can reference (#296). */
export type ComicNode = {
  nodeId: string
  projectId: string
  projectName: string
  level: string
  /** The project's own name for the level; null means the built-in word. */
  levelLabel: string | null
  title: string | null
}

export const comicLevel = (node: ComicNode) =>
  levelName({ key: node.level, label: node.levelLabel }, levelWord)

export const comicName = (node: ComicNode) =>
  nameOf(node, levelNames([{ key: node.level, label: node.levelLabel }]))

/** An entry in reading order; `available` is false when its node no longer fits the collection. */
export type ComicEntry = ComicNode & { available: boolean }

export type ComicCollectionKind = 'story-arc' | 'event' | 'volume'

export type ComicCollection = {
  id: string
  kind: ComicCollectionKind
  /** The one project a volume belongs to (#297); null for arcs and events. */
  projectId: string | null
  name: string
  summary: string | null
  sortOrder: number
  version: number
  entries: ComicEntry[]
}

export type ComicCollections = { collections: ComicCollection[]; candidates: ComicNode[] }

export type ComicCollectionInput = {
  kind?: ComicCollectionKind
  projectId?: string
  name: string
  summary: string | null
  expectedVersion?: number
}

const base = (universeId: string) => `/api/universes/${universeId}/comic-collections`
const post = (url: string, body: unknown) =>
  apiFetch<void>(url, { method: 'POST', body: JSON.stringify(body) })

/** Without a project: arcs and events. With one: that project's volumes and its nodes only. */
export const listComicCollections = (
  universeId: string,
  signal?: AbortSignal,
  projectId?: string,
) =>
  apiFetch<ComicCollections>(
    projectId ? `${base(universeId)}?projectId=${projectId}` : base(universeId),
    { signal },
  )

export const createComicCollection = (universeId: string, input: ComicCollectionInput) =>
  post(base(universeId), input)

export const saveComicCollection = (universeId: string, id: string, input: ComicCollectionInput) =>
  apiFetch<void>(`${base(universeId)}/${id}`, { method: 'PUT', body: JSON.stringify(input) })

export const deleteComicCollection = (universeId: string, id: string) =>
  apiFetch<void>(`${base(universeId)}/${id}`, { method: 'DELETE' })

export const moveComicCollection = (universeId: string, id: string, place: number) =>
  post(`${base(universeId)}/${id}/move`, { place })

export const addComicEntry = (universeId: string, id: string, nodeId: string) =>
  post(`${base(universeId)}/${id}/entries`, { nodeId })

export const removeComicEntry = (universeId: string, id: string, nodeId: string) =>
  apiFetch<void>(`${base(universeId)}/${id}/entries/${nodeId}`, { method: 'DELETE' })

export const moveComicEntry = (universeId: string, id: string, nodeId: string, place: number) =>
  post(`${base(universeId)}/${id}/entries/${nodeId}/move`, { place })

/** What the edit drawer is for: a new collection of one kind, or an existing one. */
export type Editing = { kind: ComicCollectionKind; collection: ComicCollection | null }
