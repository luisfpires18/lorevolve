import type { ReactNode } from 'react'
import { t } from '../i18n'
import { ApiError } from './api'

/**
 * How much a confirmation is about to cost. `neutral` takes nothing away, so its confirm button has the focus.
 * `warning` takes something away that can be brought back (the Trash). `destructive` cannot be undone - unsaved work, a
 * permanent delete - and its confirm button is the danger one. Both start on Cancel.
 */
export type ConfirmVariant = 'neutral' | 'warning' | 'destructive'

export interface ConfirmOptions {
  /** The question, naming what it is about: "Move “Thalori's Origins” to the Trash?" */
  title: ReactNode
  /** What happens, in a sentence or two. */
  message?: ReactNode
  /** What goes with it, one line each: "3 chapters", "6 scenes, with every manuscript". */
  details?: ReactNode[]
  /** The verb, never OK: "Move to Trash", "Discard changes". */
  confirmLabel: string
  cancelLabel?: string
  variant?: ConfirmVariant
  /** Said on the confirm button while `action` runs: "Moving…". */
  busyLabel?: string
  /**
   * The operation itself, run by the dialog: it closes only once this succeeds. A failure keeps it open with the reason -
   * `failure` (a sentence, or one worked out from the error), else an `ApiError`'s own message - and the author may try
   * again or cancel.
   */
  action?: () => Promise<unknown>
  failure?: string | ((error: unknown) => string)
  /**
   * A second way out for a `warning` question that moves something to the Trash: "Delete permanently", offered only when
   * this is passed (the caller checks the owner's capability). It swaps the dialog to a `destructive` second stage with
   * its own words; `action` there runs the move and the erase.
   */
  permanent?: PermanentOption
}

export interface PermanentOption {
  title: ReactNode
  message?: ReactNode
  details?: ReactNode[]
  confirmLabel: string
  busyLabel?: string
  failure?: string | ((error: unknown) => string)
  /** The move to the Trash, then the erase. A retry after a failed erase must not move it twice. */
  action: () => Promise<unknown>
  /** True once the move happened: a Cancel on the second stage then answers `true`, as the plain question would have. */
  trashed?: () => boolean
}

/** `false`: cancelled, nothing done. `true`: confirmed (moved to the Trash). `'erased'`: deleted permanently. */
export type ConfirmOutcome = boolean | 'erased'

export function failureText(error: unknown, failure: ConfirmOptions['failure']) {
  if (typeof failure === 'function') return failure(error)
  if (error instanceof ApiError) return error.message
  return failure ?? t('shell.confirm.failed')
}

export interface ConfirmRequest {
  id: number
  options: ConfirmOptions
  resolve: (outcome: ConfirmOutcome) => void
}

// One dialog at a time, app-wide: a second question waits for the first to be answered.
let queue: ConfirmRequest[] = []
let nextId = 1
const listeners = new Set<() => void>()

function emit() {
  for (const listener of listeners) listener()
}

export function subscribeConfirm(listener: () => void) {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

/** The question on screen, if any. */
export function currentConfirm() {
  return queue[0] ?? null
}

/** Answers a question: it leaves the queue, and whoever asked hears `confirmed`. */
export function settleConfirm(request: ConfirmRequest, confirmed: ConfirmOutcome) {
  queue = queue.filter((each) => each !== request)
  emit()
  request.resolve(confirmed)
}

/**
 * Asks before something consequential, in LorEvolve's own dialog (Issue #50), and answers true once it is confirmed - and,
 * when `action` is given, once that has succeeded. Cancel, Escape and a press outside answer false and run nothing.
 * A `permanent` delete answers true as well: the thing is gone from where the caller stood, as after a move to the Trash.
 * A caller that must tell the two apart asks `confirmOutcome`.
 * Callable from anywhere, components or not; `ConfirmHost` (components/ConfirmDialog), mounted once beside the router, draws it.
 */
export async function confirmAction(options: ConfirmOptions): Promise<boolean> {
  return (await confirmOutcome(options)) !== false
}

/** `confirmAction`, answering how it was confirmed: `true` (the plain way, or moved to the Trash) or `'erased'`. */
export function confirmOutcome(options: ConfirmOptions): Promise<ConfirmOutcome> {
  return new Promise((resolve) => {
    queue = [...queue, { id: nextId++, options, resolve }]
    emit()
  })
}

/**
 * The one question before unsaved work is let go: Keep editing has the focus, and Discard changes is the danger button.
 * `title` names what is open - "Close the article without saving your changes?" - when that says more than the default.
 * Every default is read here, when the question is asked, so it is in the language the reader has at that moment.
 */
export async function confirmDiscard(title?: ReactNode): Promise<boolean> {
  return (
    (await confirmAction({
      title: title ?? t('shell.confirm.discard.title'),
      message: t('shell.confirm.discard.message'),
      confirmLabel: t('shell.confirm.discard.confirm'),
      cancelLabel: t('shell.confirm.discard.cancel'),
      variant: 'destructive',
    })) !== false
  )
}

/**
 * Asks before a delete (`destructive` unless the place says otherwise), then runs it the place's way. With `run`, the
 * list's own runner marks it busy, deletes and refreshes. With `setBusy` and `fail`, `work` refreshes itself. With
 * neither, the dialog runs `work` and stays open on a failure.
 */
export async function confirmDelete(
  options: Omit<ConfirmOptions, 'action'>,
  work: () => Promise<unknown>,
  runner?:
    | ((work: () => Promise<unknown>) => void)
    | { setBusy: (busy: boolean) => void; fail: (error: unknown) => void },
) {
  const ask: ConfirmOptions = { variant: 'destructive', ...options }
  if (!runner) {
    await confirmAction({ ...ask, action: work })
    return
  }
  if (!(await confirmAction(ask))) return
  if (typeof runner === 'function') {
    runner(work)
    return
  }
  runner.setBusy(true)
  await work().catch(runner.fail)
}
