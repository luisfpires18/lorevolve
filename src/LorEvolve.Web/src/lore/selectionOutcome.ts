import { t, tn } from '../i18n'
import type { TrashRun } from './trashSelectedRun'

/**
 * What a Move to Trash or Delete permanently run says when it ends. With nothing left selected it is a page `notice`;
 * with rows still selected it is the bar's `problem` line (which says how many, why, and what is in the Trash).
 */
export function selectionOutcome(erase: boolean, count: number, run: TrashRun, reason: string) {
  const gone = run.gone.length
  const inTrash = run.inTrash.length
  const done = run.done.length
  const left = run.failed.length - gone + run.unprocessed.length
  const goneText = gone > 0 ? tn('lore.page.trash.gone', gone, { n: gone }) : ''
  if (left === 0) {
    const movedText =
      done === 0
        ? ''
        : erase
          ? tn('lore.page.erase.done', done, { n: done })
          : tn('lore.page.trash.moved', done, { n: done })
    return { left, notice: [movedText, goneText].filter(Boolean).join(' '), problem: '' }
  }
  const partial = erase
    ? [
        t('lore.page.erase.deletedOf', { done, total: count }),
        tn('lore.page.erase.stillSelected', left, { n: left }),
        reason,
        inTrash > 0 ? tn('lore.page.erase.inTrash', inTrash, { n: inTrash }) : '',
      ]
        .filter(Boolean)
        .join(' ')
    : tn('lore.page.trash.partial', left, { moved: done, total: count, n: left, reason })
  return { left, notice: '', problem: [partial, goneText].filter(Boolean).join(' ') }
}
