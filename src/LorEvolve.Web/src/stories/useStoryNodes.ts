import { useCallback, useEffect, useRef, useState } from 'react'
import {
  addableLevels,
  createNode,
  deleteNode,
  getStructure,
  type ProjectNodeSummary,
  type ProjectStructureTree,
} from '../projectEntities/structure'
import { levelNames } from '../projectEntities/levelWords'
import { confirmRemoveNode } from '../projectEntities/nodeRemoval'
import { t } from '../i18n'
import { useLoadedList } from '../lib/useLoadedList'

/** The level a story's own nodes hang under (#616): its custom levels start below Beat. */
const BEAT = 'beat'

/**
 * A story's levels and the nodes of its custom levels below Beat (#599), read once for the whole page. `StoryPage` owns
 * the one call and passes the result down. A failed read leaves `tree` null: no node list, no Add button and no Arc
 * control, a retry in their place, and never a blocked story.
 */
export function useStoryNodes(storyId: string) {
  const [editing, setEditing] = useState<string | null>(null)
  const read = useCallback((signal?: AbortSignal) => getStructure(storyId, signal), [storyId])
  const { data, failed, busy, setBusy, refresh, failing, run } =
    useLoadedList<ProjectStructureTree>(read, t('projects.structure.failed'))
  const tree = data
  // One stable re-read, so a view can ask for it once when it mounts.
  const latest = useRef(refresh)
  useEffect(() => {
    latest.current = refresh
  })
  const reread = useCallback(() => latest.current(), [])
  const names = levelNames(tree?.levels ?? [])

  /** A new node right under a beat, or under another node; it opens in the drawer once the tree has it. */
  function add(level: string, parentId: string | null, beatId?: string) {
    setBusy(true)
    createNode(storyId, { level, parentId, beatId: parentId === null ? beatId : undefined })
      .then((created) => refresh().then(() => setEditing(created.id)))
      .catch(failing)
  }

  async function remove(current: ProjectStructureTree, node: ProjectNodeSummary) {
    if (!(await confirmRemoveNode(current, node, names))) return
    run(() => deleteNode(storyId, node.id))
  }

  return {
    storyId,
    tree,
    names,
    /** The custom levels a beat may hold directly; none for a story with only the built-in levels. */
    beatLevels: tree ? addableLevels(tree, BEAT) : [],
    /** The levels read is in: Arc controls wait for it (`canUseArc`). */
    loaded: tree !== null,
    /** The first read failed: the page shows `LoadError` with a retry, and no Arc control until it succeeds. */
    readFailed: tree ? null : failed,
    failed: tree ? failed : null,
    busy,
    editing,
    setEditing,
    refresh: reread,
    failing,
    run,
    add,
    remove,
  }
}

export type StoryNodes = ReturnType<typeof useStoryNodes>
