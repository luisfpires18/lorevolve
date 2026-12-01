/**
 * The publication side of restoring an entry whose type was deleted (#610). The server keeps the selection only for
 * someone who can publish, so the question is asked first for them, and a restore without that right is private.
 */

/** `confirm` shows the existing publication question first; `recover` opens the recovery drawer straight away. */
export function recoveryStart(selected: boolean, canPublish: boolean): 'confirm' | 'recover' {
  return selected && canPublish ? 'confirm' : 'recover'
}

/** What the outcome line adds after the restore: the server made it private, the author's choice, or nothing. */
export function recoveryPrivacy(
  selected: boolean,
  canPublish: boolean,
  keepPrivate: boolean,
): 'restoredPrivately' | 'keptPrivate' | null {
  if (selected && !canPublish) return 'restoredPrivately'
  return keepPrivate ? 'keptPrivate' : null
}
