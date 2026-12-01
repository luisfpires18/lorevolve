import { useRef, useState } from 'react'
import { t } from '../i18n'
import { ApiError } from '../lib/api'
import { confirmDelete } from '../lib/confirm'
import { useDiscardGuard } from '../lib/useDiscardGuard'
import { useDraftForm } from '../lib/useDraftForm'
import { useFormSave } from '../lib/useFormSave'
import { useSaveShortcut } from '../lib/useSaveShortcut'
import {
  conflictLevels,
  currentVersionOf,
  levelChanges,
  levelRequest,
  rowsOf,
  type LevelRow,
} from './levelRows'
import {
  getProjectLevels,
  PROJECT_LEVELS_CHANGED,
  PROJECT_STRUCTURE_CONFLICT,
  restoreProjectLevels,
  saveProjectLevels,
  type ProjectLevelsResponse,
} from './levels'
import { capital, levelWord } from './levelWords'

/** A level's built-in word, capitalised. */
export const levelWordOf = (key: string) => capital(levelWord(key))

/**
 * The Levels page's draft and what its buttons do (#646): edit rows, save over the version read, discard, restore the
 * defaults, and the two refusals a save can meet. A save the server refuses for content in a level, or for a newer
 * version, saves nothing and keeps the draft; the server never moves or deletes content itself.
 */
export function useLevelsEditor(projectId: string, initial: ProjectLevelsResponse) {
  const [saved, setSaved] = useState(initial)
  const [conflict, setConflict] = useState<{ key: string; nodes: number }[] | null>(null)
  const [staleVersion, setStaleVersion] = useState<string | null>(null)
  const [saves, setSaves] = useState(0)
  const added = useRef(0)
  const form = useDraftForm(() => ({ rows: rowsOf(initial.levels, levelWordOf) }), {
    measure: (draft) => ({ rows: draft.rows.map((row) => ({ ...row, label: row.label.trim() })) }),
  })
  const rows = form.draft.rows
  const setRows = (next: LevelRow[]) => form.edit({ rows: next })

  /** Both refusals, said by the page: true when this was one of them. */
  function refused(error: unknown) {
    if (!(error instanceof ApiError)) return false
    if (error.code === PROJECT_STRUCTURE_CONFLICT) setConflict(conflictLevels(error.problem))
    else if (error.code === PROJECT_LEVELS_CHANGED) setStaleVersion(currentVersionOf(error.problem))
    else return false
    return true
  }

  const saver = useFormSave({
    // A name error shows on its row; any other refused field is said once, above the list.
    needChange: (errors) =>
      Object.entries(errors)
        .filter(([field]) => !/^levels\[\d+\]\.label$/.test(field))
        .map(([, message]) => message)
        .join(' ') || null,
    failed: t('projects.levels.saveFailed'),
    refusal: refused,
  })
  useDiscardGuard(form.isDirty, t('projects.levels.leave'))

  function adopt(response: ProjectLevelsResponse) {
    const next = { rows: rowsOf(response.levels, levelWordOf) }
    setSaved(response)
    form.setInitial(next)
    form.setDraft(next)
  }

  function clearRefusals() {
    setConflict(null)
    setStaleVersion(null)
  }

  async function submit() {
    if (!form.isDirty) return
    clearRefusals()
    const keys = saved.levels.map((level) => level.key)
    const ok = await saver.save(() =>
      saveProjectLevels(projectId, levelRequest(rows, keys, levelWordOf), saved.version).then(
        adopt,
      ),
    )
    if (ok) setSaves((count) => count + 1)
  }
  useSaveShortcut(() => void submit(), { enabled: form.isDirty && !saver.isSaving })

  function discard() {
    form.setDraft(form.initial)
    saver.setMessage(null)
    saver.setFieldErrors({})
    clearRefusals()
  }

  function loadSaved() {
    clearRefusals()
    return saver.save(() => getProjectLevels(projectId).then(adopt))
  }

  function keepMine() {
    if (staleVersion) setSaved({ ...saved, version: staleVersion })
    setStaleVersion(null)
  }

  function restore() {
    return confirmDelete(
      {
        title: t('projects.levels.restoreTitle'),
        message: t('projects.levels.restoreMessage'),
        confirmLabel: t('projects.levels.restore'),
        busyLabel: t('projects.levels.restoring'),
        variant: 'warning',
        failure: t('projects.levels.restoreFailed'),
      },
      async () => {
        clearRefusals()
        try {
          adopt(await restoreProjectLevels(projectId, saved.version))
        } catch (error) {
          // The page shows the same refusals as for a save, and the dialog closes.
          if (!refused(error)) throw error
        }
      },
    )
  }

  function move(index: number, step: -1 | 1) {
    const next = [...rows]
    ;[next[index], next[index + step]] = [next[index + step], next[index]]
    setRows(next)
  }

  function add() {
    added.current += 1
    // A colon is not a valid key character, so a temporary key never meets a real one.
    setRows([
      ...rows,
      { key: `new:${added.current}`, label: '', isOptional: false, usesWord: false },
    ])
  }

  return {
    saved,
    rows,
    isDirty: form.isDirty,
    saver,
    saves,
    conflict,
    staleVersion,
    changes: levelChanges(saved.levels, rows, levelWordOf),
    submit,
    discard,
    restore,
    loadSaved,
    keepMine,
    move,
    add,
    update: (key: string, part: Partial<LevelRow>) =>
      setRows(rows.map((row) => (row.key === key ? { ...row, ...part } : row))),
    remove: (key: string) => setRows(rows.filter((row) => row.key !== key)),
  }
}
