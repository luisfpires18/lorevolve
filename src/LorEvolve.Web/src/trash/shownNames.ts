const SHOWN_NAMES = 5

/** The first rows with a name to list in a bulk question, and how many more were selected (none when no row has a name). */
export function shownNames<T extends { name: string }>(items: T[], count: number) {
  const shown = items.filter((item) => item.name.trim() !== '').slice(0, SHOWN_NAMES)
  return { shown, more: shown.length > 0 && count > shown.length ? count - shown.length : 0 }
}
