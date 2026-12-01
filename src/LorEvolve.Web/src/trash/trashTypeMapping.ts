import type {
  TrashRecoveryFieldMapping,
  TrashRecoverySourceField,
  TrashRecoveryTargetField,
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

/** The target fields a source field can go to: the same kind only, as the API checks. */
export function choicesFor(source: TrashRecoverySourceField, targets: TrashRecoveryTargetField[]) {
  return targets.filter((target) => target.kind === source.kind)
}

/**
 * What the drawer needs to say before Restore: the source fields still undecided, a target chosen twice, the required
 * target fields no choice fills, and the pictures "do not keep" deletes for good. Restore waits until all but the last
 * are empty.
 */
export function mappingState(
  sources: TrashRecoverySourceField[],
  targets: TrashRecoveryTargetField[],
  mapping: RecoveryMapping,
) {
  const undecided = sources.filter((source) => !(source.id in mapping))
  const chosen = sources.map((source) => mapping[source.id]).filter((id): id is string => !!id)
  const doubled = chosen.some((id, index) => chosen.indexOf(id) !== index)
  const requiredMissing = targets.filter(
    (target) => target.isRequired && !chosen.includes(target.id),
  )
  const picturesLost = sources.filter((source) => source.hasPicture && mapping[source.id] === null)
  return {
    undecided,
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
