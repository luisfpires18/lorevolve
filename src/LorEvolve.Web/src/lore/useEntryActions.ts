import { emptyValue, valuedFields } from './document'
import { blockingFindingsOf } from '../canon/blocked'
import { isChangedElsewhere } from '../lib/editConflict'
import type { CanonStatusValue } from './types'
import { useEntrySource } from './entrySource'
import { confirmOutcome } from '../lib/confirm'
import { useOutletContext } from 'react-router-dom'
import type { WorkspaceContext } from '../pages/UniverseWorkspace'
import { useUniverseAccess } from '../universes/access'
import { useAuth } from '../auth/useAuth'
import { permanentOption } from '../trash/permanentOption'
import { TrashKind } from '../trash/types'
import { useI18n } from '../i18n'
import { draftFromDetail } from './entryDraft'
import type { NavigateFunction } from 'react-router-dom'
import type { useEntryLoad } from './useEntryLoad'
import type { useEntryState } from './useEntryState'

/** The entry's one-press writes: a Canon status change and Move to Trash. */
export function useEntryActions({
  draft,
  setDraft,
  isEditing,
  setMessage,
  setImportOutcome,
  setBlocked,
  runSave,
  selectedType,
  entityId,
  detail,
  setDetail,
  setHistoryKey,
  navigate,
}: ReturnType<typeof useEntryState> &
  ReturnType<typeof useEntryLoad> & {
    entityId: string | undefined
    isEditing: boolean
    navigate: NavigateFunction
  }) {
  const { t } = useI18n()
  const entrySource = useEntrySource()
  const { universe } = useOutletContext<WorkspaceContext>()
  const canErase = useUniverseAccess().permanentlyDelete
  const accountId = useAuth().user?.id
  const isNew = entityId === undefined

  /**
   * The one-click promotion, which saves on the spot rather than through the editor.
   *
   * It is a gated write like any other, so a refusal has to read as one: the same notice
   * the edit form shows, and the step the author had before, because nothing moved. The
   * optimistic step is rolled back on any failure - leaving it pressed would claim a
   * status the server refused.
   */
  async function changeCanon(next: CanonStatusValue) {
    if (!draft) return
    const previous = draft.canonStatus
    const updated = { ...draft, canonStatus: next }
    setDraft(updated)

    if (isNew || isEditing) return

    setBlocked(null)
    setImportOutcome(null)
    // Every refusal is handled inside: the step is rolled back first, then the words are its own.
    await runSave(async () => {
      try {
        const definitions = selectedType?.fields ?? []
        const saved = await entrySource.save(
          entityId,
          {
            entityTypeId: updated.entityTypeId,
            name: updated.name,
            summary: updated.summary.trim() ? updated.summary.trim() : null,
            canonStatus: next,
            aliases: updated.aliases,
            tags: updated.tags,
            fields: valuedFields(definitions).map(
              (definition) => updated.fields[definition.id] ?? emptyValue(definition),
            ),
            expectedVersion: detail?.version,
          },
          detail,
        )
        setDetail(saved)
        setDraft(draftFromDetail(saved))
        setHistoryKey((key) => key + 1)
      } catch (error: unknown) {
        setDraft({ ...updated, canonStatus: previous })

        const blocking = blockingFindingsOf(error)
        if (blocking) {
          setBlocked(blocking)
        } else if (isChangedElsewhere(error, entrySource.changedCode) && entityId !== undefined) {
          // Nothing unsaved is at stake here: the page reads the entry as it now is, and the author chooses again.
          try {
            const latest = await entrySource.get(entityId)
            setDetail(latest)
            setDraft(draftFromDetail(latest))
            setHistoryKey((key) => key + 1)
          } catch {
            /* The message below still holds; the page shows what it last read. */
          }
          setImportOutcome(null)
          setMessage(t('entity.page.canon.changedElsewhere'))
        } else {
          setImportOutcome(null)
          setMessage(t('entity.page.canon.failed'))
        }
      }
    })
  }

  /**
   * Moves the entry to the Trash. Nothing is destroyed, and the wording says so: the article,
   * the fields, the history and every connection stay stored, and Trash restores them whole.
   */
  async function moveToTrash() {
    if (isNew) return
    setImportOutcome(null)
    const isProject = entrySource.kind === 'project'
    const outcome = await confirmOutcome({
      title: t('entity.page.trash.title'),
      message: t(isProject ? 'entity.page.trash.projectMessage' : 'entity.page.trash.message'),
      confirmLabel: t('entity.page.trash.confirm'),
      busyLabel: t('entity.page.trash.busy'),
      failure: t('entity.page.trash.failed'),
      variant: 'warning',
      action: () => entrySource.remove(entityId),
      permanent: permanentOption({
        can: canErase,
        universeId: universe.id,
        kind: TrashKind.Entry,
        id: entityId,
        name: draft?.name ?? detail?.name ?? '',
        trash: () => entrySource.remove(entityId),
        accountId,
      }),
    })
    if (!outcome) return
    // An erased project entry has nothing waiting in the Trash, so its author goes back to the project's list.
    const next =
      isProject && outcome === 'erased' ? entrySource.href.list() : entrySource.href.afterRemove
    await navigate(next, { replace: true })
  }

  /**
   * Copies a lore entity's values onto this project entry (the source reads the lore, it never writes it). The page then
   * shows the entry as it now is; what could not be copied is named, since the values that did arrive look complete.
   */
  async function importLore(loreEntityId: string, loreName: string) {
    if (isNew || entityId === undefined || !entrySource.importLore) return
    setMessage(null)
    setImportOutcome(null)
    await runSave(async () => {
      try {
        const done = await entrySource.importLore!(entityId, loreEntityId, detail?.version ?? null)
        setDetail(done.detail)
        setDraft(draftFromDetail(done.detail))
        setHistoryKey((key) => key + 1)
        const fields = done.imported.join(', ')
        const skipped = done.skipped.join(', ')
        const key = done.imported.length > 0 ? 'done' : 'nothing'
        setImportOutcome(
          t(`projects.entries.import.${key}${done.skipped.length > 0 ? 'Skipped' : ''}`, {
            name: loreName,
            fields,
            skipped,
          }),
        )
      } catch (error: unknown) {
        if (isChangedElsewhere(error, entrySource.changedCode)) {
          let refreshed = true
          try {
            const latest = await entrySource.get(entityId)
            setDetail(latest)
            setDraft(draftFromDetail(latest))
            setHistoryKey((key) => key + 1)
          } catch {
            refreshed = false
          }
          // Only claim the latest version is shown when it was read.
          setImportOutcome(
            t(
              refreshed
                ? 'projects.entries.import.changedElsewhere'
                : 'projects.entries.import.changedElsewhereStale',
            ),
          )
        } else {
          setMessage(t('projects.entries.import.failed'))
        }
      }
    })
  }

  return { changeCanon, moveToTrash, importLore }
}
