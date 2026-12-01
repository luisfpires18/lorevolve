/**
 * The two calls behind "Delete permanently" on a live row: the move to the Trash, then the erase. Once the move has
 * gone through it is never repeated - a retry after a failed erase only erases - and `trashed()` says so. Resolves the
 * ids the erase answered (the scenes that went).
 */
export function permanentSteps(trash: () => Promise<unknown>, erase: () => Promise<string[]>) {
  let moved = false
  return {
    trashed: () => moved,
    async run() {
      if (!moved) {
        await trash()
        moved = true
      }
      return erase()
    },
  }
}
