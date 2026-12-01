import type {
  TrashRecoveryFieldMapping,
  TrashRecoverySourceField,
  TrashRecoveryTargetField,
  TrashTypeRecoveryPreview,
} from './types'

/**
 * Where each source field of a deleted type goes, by its id: a target field's id, `null` for the author's explicit "do
 * not keep", or absent while nothing is chosen yet. Every source field must be decided before a restore (#610).
 */
export type RecoveryMapping = Record<string, string | null>

/** The suggested pairings as the starting choice; a source field nothing suggests stays undecided. */
export function initialMapping(suggested: TrashRecoveryFieldMapping[]): RecoveryMapping {
  return Object.fromEntries(suggested.map((pair) => [pair.fromFieldId, pair.toFieldId]))
}

/**
 * The target fields a source field can go to: the same kind, with every chosen text among its options, and not a pair the
 * API's link rule refuses (`refused`), as the restore checks.
 */
export function choicesFor(
  source: TrashRecoverySourceField,
  targets: TrashRecoveryTargetField[],
  refused: TrashRecoveryFieldMapping[] = [],
) {
  const has = (target: TrashRecoveryTargetField, text: string) =>
    target.options.some((option) => option.toLowerCase() === text.toLowerCase())
  return targets.filter(
    (target) =>
      target.kind === source.kind &&
      source.optionTexts.every((text) => has(target, text)) &&
      !refused.some((pair) => pair.fromFieldId === source.id && pair.toFieldId === target.id),
  )
}

/**
 * What the drawer needs to say before Restore: the source fields still undecided, a target chosen twice, the required
 * target fields no choice fills, the fields the type has no place for, and the pictures "do not keep" deletes for good.
 * Restore waits until the first three are empty.
 */
export function mappingState(
  sources: TrashRecoverySourceField[],
  targets: TrashRecoveryTargetField[],
  mapping: RecoveryMapping,
  refused: TrashRecoveryFieldMapping[] = [],
) {
  const undecided = sources.filter((source) => !(source.id in mapping))
  const chosen = sources.map((source) => mapping[source.id]).filter((id): id is string => !!id)
  const doubled = chosen.some((id, index) => chosen.indexOf(id) !== index)
  const requiredMissing = targets.filter(
    (target) => target.isRequired && !chosen.includes(target.id),
  )
  const picturesLost = sources.filter((source) => source.hasPicture && mapping[source.id] === null)
  // Listed for as long as the type is picked, whatever is chosen: only "do not keep" fits them.
  const incompatible = sources.filter((source) => choicesFor(source, targets, refused).length === 0)
  return {
    undecided,
    incompatible,
    doubled,
    requiredMissing,
    picturesLost,
    canRestore: undecided.length === 0 && !doubled && requiredMissing.length === 0,
  }
}

/** The restore's body: every source field once, in the order the preview listed them. */
export function toRequest(
  sources: TrashRecoverySourceField[],
  mapping: RecoveryMapping,
): TrashRecoveryFieldMapping[] {
  return sources.map((source) => ({
    fromFieldId: source.id,
    toFieldId: mapping[source.id] ?? null,
  }))
}

/**
 * Lets only the newest of overlapping reads land: `next()` before a read, `isCurrent(ticket)` after it, and `cancel()`
 * when the drawer closes, so an older answer never replaces the preview of the entry or type now chosen.
 */
export function latestOnly() {
  let newest = 0
  return {
    next: () => ++newest,
    isCurrent: (ticket: number) => ticket === newest,
    cancel: () => {
      newest += 1
    },
  }
}

/**
 * Runs one task behind a `latestOnly` gate: its result, its failure and its completion each reach their handler only
 * while no newer task and no cancel has happened since it began, so a stale one never touches the current entry.
 */
export async function runLatest<T>(
  gate: ReturnType<typeof latestOnly>,
  task: () => Promise<T>,
  handlers: {
    ok: (value: T) => Promise<void> | void
    fail: (error: unknown) => void
    done: () => void
  },
) {
  const ticket = gate.next()
  try {
    const value = await task()
    if (gate.isCurrent(ticket)) await handlers.ok(value)
  } catch (error: unknown) {
    if (gate.isCurrent(ticket)) handlers.fail(error)
  } finally {
    if (gate.isCurrent(ticket)) handlers.done()
  }
}

/** One preview answer, tagged with the entry and the round (each open and each pick) it was read for. */
export interface RecoveryAnswer {
  entryId: string
  round: number
  preview: TrashTypeRecoveryPreview
}

/**
 * What the drawer shows from the last answer: `preview` keeps the entry's types and fields on screen through a failed or
 * pending read; `current` is the answer of this round only, the one Restore may use. An answer of an earlier round
 * (the same type picked again, or a closed drawer) never counts, and shows no target.
 */
export function previewFor(shown: RecoveryAnswer | null, entryId: string | null, round: number) {
  const answer = entryId && shown?.entryId === entryId ? shown : null
  const current = answer?.round === round ? answer.preview : null
  const preview = answer ? (current ?? { ...answer.preview, target: null }) : null
  return { current, preview }
}
