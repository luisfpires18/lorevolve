// The words a story page uses for its levels (#599), import-free so `node --test` can run them.

/** The part of a project level a story's words need: its key and the author's label (null: the built-in word). */
export interface StoryLevel {
  key: string
  label: string | null
}

/** The author's label for a level, or null when it has none: the page then keeps today's built-in strings. */
export function storyWord(levels: readonly StoryLevel[], key: string) {
  return levels.find((level) => level.key === key)?.label ?? null
}

/**
 * Whether the story's existing arcs stay grouped on the page. An unread list (a failed read, or a page outside a story)
 * counts as yes, so content never hides; only a read that confirms no Arc level flattens them.
 */
export function hasArc(levels: readonly StoryLevel[]) {
  return levels.length === 0 || levels.some((level) => level.key === 'arc')
}

/**
 * Whether Arc controls (New arc, move to an arc, the chapter form's arc pick) may show: only once the read has
 * confirmed an Arc level (`levels` null: unread or failed), so a control the API would reject never appears.
 */
export function canUseArc(levels: readonly StoryLevel[] | null) {
  return levels !== null && levels.some((level) => level.key === 'arc')
}

/** `renamed(label)` when the author named the level, else `fallback`: the built-in string, left untouched. */
export function renamedOr(
  levels: readonly StoryLevel[],
  key: string,
  fallback: string,
  renamed: (label: string) => string,
) {
  const word = storyWord(levels, key)
  return word === null ? fallback : renamed(word)
}
