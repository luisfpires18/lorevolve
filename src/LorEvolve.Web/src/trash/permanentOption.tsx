import type { ReactNode } from 'react'
import { t, tx } from '../i18n'
import { failureText, type PermanentOption } from '../lib/confirm'
import { discardDraft } from '../lib/localDrafts'
import { deleteFromTrash } from './api'
import { permanentSteps } from './permanentSteps'
import { TrashKind, type TrashItem, type TrashKindValue } from './types'

/** What goes with a row, one line, for the kinds where it is worth saying. */
const HOLDS: Partial<Record<TrashKindValue, 'entry' | 'story' | 'scene'>> = {
  [TrashKind.Entry]: 'entry',
  [TrashKind.Story]: 'story',
  [TrashKind.Scene]: 'scene',
}

/**
 * The "Delete permanently" way out of a move-to-Trash question (Issue #604), or `undefined` when the reader may not
 * erase (only the owner can) so the dialog shows none. The move and the erase are the two existing calls; the server
 * checks each. `accountId`, when given, lets the recovery copies of what went (an entry's article, a scene's manuscript)
 * be dropped, as the Trash screen does.
 */
export function permanentOption({
  can,
  universeId,
  kind,
  id,
  name,
  trash,
  accountId,
}: {
  can: boolean
  universeId: string
  kind: TrashKindValue
  id: string
  name: string
  /** The caller's raw move to the Trash, with no screen effects: those run once the dialog answers. */
  trash: () => Promise<unknown>
  accountId?: string
}): PermanentOption | undefined {
  if (!can) return undefined
  const steps = permanentSteps(trash, async () => {
    const sceneIds = await deleteFromTrash(universeId, { kind, id } as TrashItem)
    if (accountId) {
      const scopes = [
        ...(kind === TrashKind.Entry ? [{ kind: 'article' as const, contentId: id }] : []),
        ...sceneIds.map((contentId) => ({ kind: 'manuscript' as const, contentId })),
      ]
      for (const scope of scopes) {
        void discardDraft({ accountId, universeId, ...scope }).catch(() => undefined)
      }
    }
    return sceneIds
  })
  const holds = HOLDS[kind]
  const title: ReactNode = tx('shell.confirm.permanent.title', { name: <bdi>{name}</bdi> })
  return {
    title,
    message: t('shell.confirm.permanent.message'),
    details: holds ? [t(`shell.confirm.permanent.holds.${holds}`)] : undefined,
    confirmLabel: t('shell.confirm.permanent.confirm'),
    busyLabel: t('shell.confirm.permanent.busy'),
    failure: (error) => {
      const said = failureText(error, t('shell.confirm.permanent.failed'))
      return steps.trashed() ? `${said} ${t('shell.confirm.permanent.inTrash')}` : said
    },
    action: steps.run,
    trashed: steps.trashed,
  }
}
