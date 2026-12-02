import { useCallback, useState } from 'react'
import { t } from '../i18n'
import { ApiError } from '../lib/api'
import { errorText } from '../lib/errorText'
import { useAsyncRead } from '../lib/useAsyncRead'
import { useFormSave } from '../lib/useFormSave'
import { CanonStatus, type CanonStatusValue } from '../lore/types'
import {
  getNode,
  NODE_CHANGED,
  PANEL_SCRIPT,
  saveNode,
  scriptOf,
  type PanelScript,
  type ProjectNodeDetail,
  type ProjectNodeUpdate,
} from './structure'

/** A node's editable text as the form holds it: empty strings, never null. */
export interface NodeDraft {
  title: string
  summary: string
  body: string
  script: PanelScript
  canonStatus: CanonStatusValue
  /** The lore entry it names (#665), as the picker holds it. */
  canonEntity: { id: string; name: string } | null
}

const NO_DRAFT: NodeDraft = {
  title: '',
  summary: '',
  body: '',
  script: { dialogue: '', caption: '', sfx: '', notes: '' },
  canonStatus: CanonStatus.Draft,
  canonEntity: null,
}

export const draftOf = (node: ProjectNodeDetail): NodeDraft => ({
  title: node.title ?? '',
  summary: node.summary ?? '',
  body: node.body ?? '',
  script: scriptOf(node),
  canonStatus: node.canonStatus,
  canonEntity:
    node.canonEntityId && node.canonEntityName
      ? { id: node.canonEntityId, name: node.canonEntityName }
      : null,
})

/**
 * The code alone, without the 409 `isChangedElsewhere` also checks: the node drawer's and a page's panel cards' own
 * rule, kept as it is (G14).
 */
export const nodeChangedCode = (error: unknown) =>
  error instanceof ApiError && error.code === NODE_CHANGED

/**
 * What a save changes. The title and summary go back as they were read unless given; a null script sends none. An
 * omitted status sends none, so the server keeps it (#598): panel cards and Script parts have no picker. The lore
 * link goes back as read unless given (#665): the PUT replaces it, so a Script part's save keeps it.
 */
export interface NodeSaveFields {
  title?: string | null
  summary?: string | null
  body: string
  script: PanelScript | null
  canonStatus?: CanonStatusValue
  canonEntity?: NodeDraft['canonEntity']
}

/**
 * The link a save sends (#665). One whose entry is in the Trash shows as none and is kept, so restoring the entry
 * brings it back; choosing an entry replaces it and clearing a shown one clears it.
 */
const linkOf = (node: ProjectNodeDetail, chosen: NodeSaveFields['canonEntity']) =>
  chosen === undefined
    ? node.canonEntityId
    : (chosen?.id ?? (node.canonEntityName ? null : node.canonEntityId))

/** The nine fields `saveNode` takes, over the version the node was read at (ADR 0043): the PUT replaces them all. */
export function nodeSaveBody(
  node: ProjectNodeDetail,
  {
    title = node.title,
    summary = node.summary,
    body,
    script,
    canonStatus,
    canonEntity,
  }: NodeSaveFields,
): ProjectNodeUpdate {
  return {
    title,
    summary,
    body: body || null,
    expectedVersion: node.version,
    dialogue: script?.dialogue || null,
    caption: script?.caption || null,
    sfx: script?.sfx || null,
    notes: script?.notes || null,
    canonEntityId: linkOf(node, canonEntity),
    ...(canonStatus === undefined ? {} : { canonStatus }),
  }
}

/**
 * One project node read and saved with the changed-elsewhere rule: the node drawer, a page's panel cards and a Script
 * part. The read fills the draft; `reload` reads again quietly (the node stays shown, and a failure says so in
 * `message`), `retry` shows loading again. A save refused by `isChanged` sets `changed`; any other refusal is the
 * message. `message` is also the caller's own line (a panel's "saved"). Catalogue: `docs/design/ui-components.md`.
 */
export function useNodeEdit(
  projectId: string,
  nodeId: string,
  isChanged: (error: unknown) => boolean,
) {
  const [draft, setDraft] = useState<NodeDraft>(NO_DRAFT)
  const [changed, setChanged] = useState(false)
  const form = useFormSave({
    needChange: null,
    failed: t('projects.structure.failed'),
    refusal: (error) => {
      if (!isChanged(error)) return errorText(error, t('projects.structure.failed'))
      setChanged(true)
      return true
    },
  })
  const { setMessage } = form

  const read = useCallback(
    (signal: AbortSignal) =>
      getNode(projectId, nodeId, signal).then(
        (node) => {
          if (!signal.aborted) {
            setDraft(draftOf(node))
            setChanged(false)
            setMessage(null)
          }
          return node
        },
        (error: unknown) => {
          if (!signal.aborted) setMessage(errorText(error, t('projects.structure.failed')))
          throw error
        },
      ),
    [projectId, nodeId, setMessage],
  )
  const { load, setLoad, retry, refresh } = useAsyncRead(read)
  const node = load.kind === 'ready' ? load.value : null

  const isDirty =
    node !== null &&
    (draft.title !== (node.title ?? '') ||
      draft.summary !== (node.summary ?? '') ||
      draft.body !== (node.body ?? '') ||
      draft.canonStatus !== node.canonStatus ||
      (draft.canonEntity?.id ?? null) !== (node.canonEntityName ? node.canonEntityId : null) ||
      PANEL_SCRIPT.some((part) => draft.script[part] !== (node[part] ?? '')))

  /** Saves `fields` over the node as read; `done` gets the saved node. Resolves `true` when it saved. */
  async function save(fields: NodeSaveFields, done: (saved: ProjectNodeDetail) => void) {
    if (!node) return false
    setChanged(false)
    return form.save(async () =>
      done(await saveNode(projectId, node.id, nodeSaveBody(node, fields))),
    )
  }

  return {
    node,
    setNode: (next: ProjectNodeDetail) => setLoad({ kind: 'ready', value: next }),
    draft,
    setDraft,
    isDirty,
    changed,
    message: form.message,
    setMessage,
    isSaving: form.isSaving,
    save,
    retry: () => {
      setMessage(null)
      retry()
    },
    reload: refresh,
  }
}
