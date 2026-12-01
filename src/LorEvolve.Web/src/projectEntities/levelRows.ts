// The Levels page's draft and its pure helpers (#646), import-free so `node --test` can run them.

/** One level as the API returns it (#614): a stable id, the key nodes hold, the author's label (null: the built-in word). */
export interface ProjectLevel {
  id: string
  key: string
  label: string | null
  isOptional: boolean
  order: number
}

/** One row of the draft. A new row has no `id` and a temporary key; its real key is chosen when the request is made. */
export interface LevelRow {
  key: string
  id?: string
  label: string
  isOptional: boolean
  /** The saved level had no label of its own, so it shows the built-in word and stays translated while untouched. */
  usesWord: boolean
}

export interface LevelInput {
  id?: string
  key?: string
  label: string
  isOptional: boolean
}

/** The longest key the API takes, and the longest name. */
export const LEVEL_KEY_MAX = 24
export const LEVEL_NAME_MAX = 40

/**
 * A Writing story's built-in levels in order (#616, mirrors `ProjectLevels.WritingKeys`): each keeps whether it can be
 * skipped, and only Arc may be removed. Custom levels go after Beat. The server stays the authority.
 */
export const WRITING_KEYS: readonly string[] = ['arc', 'chapter', 'scene', 'beat']

/** A saved Writing built-in (a new row's temporary key never matches one). */
export const isWritingBuiltIn = (row: Pick<LevelRow, 'key'>) => WRITING_KEYS.includes(row.key)

/** Whether a story row may be removed: Arc and custom levels may, Chapter, Scene and Beat may not. */
export const writingRemovable = (row: Pick<LevelRow, 'key'>) =>
  row.key === 'arc' || !isWritingBuiltIn(row)

/** What a level is called: its label, else the built-in word. `word` names a key (`capital(levelWord(key))`). */
export const levelName = (
  level: Pick<ProjectLevel, 'key' | 'label'>,
  word: (key: string) => string,
) => level.label ?? word(level.key)

export function rowsOf(levels: readonly ProjectLevel[], word: (key: string) => string): LevelRow[] {
  return [...levels]
    .sort((a, b) => a.order - b.order)
    .map((level) => ({
      key: level.key,
      id: level.id,
      label: levelName(level, word),
      isOptional: level.isOptional,
      usesWord: level.label === null,
    }))
}

/** A key from a name: lowercase ASCII letters, digits and hyphens, accents dropped, 24 at most, `-2`, `-3` on a clash. */
export function levelKeyFor(label: string, taken: Iterable<string>) {
  const used = new Set(taken)
  const base =
    label
      .normalize('NFD')
      .replace(/\p{M}/gu, '')
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '')
      .slice(0, LEVEL_KEY_MAX)
      .replace(/-+$/, '') || 'level'
  if (!used.has(base)) return base
  for (let n = 2; ; n++) {
    const suffix = `-${n}`
    const candidate = `${base.slice(0, LEVEL_KEY_MAX - suffix.length).replace(/-+$/, '')}${suffix}`
    if (!used.has(candidate)) return candidate
  }
}

/**
 * The save body's levels, in draft order. A saved level still showing its built-in word is sent with an empty label
 * (the word stays translated); a new level gets its key from its name, clear of every key in the draft and every key
 * saved before, so a removed level's key is never reused.
 */
export function levelRequest(
  rows: readonly LevelRow[],
  savedKeys: Iterable<string>,
  word: (key: string) => string,
): LevelInput[] {
  const taken = new Set([...savedKeys, ...rows.filter((row) => row.id).map((row) => row.key)])
  return rows.map((row) => {
    const label = row.label.trim()
    if (row.id) {
      const keepsWord = row.usesWord && label === word(row.key)
      return { id: row.id, key: row.key, label: keepsWord ? '' : label, isOptional: row.isOptional }
    }
    const key = levelKeyFor(label, taken)
    taken.add(key)
    return { key, label, isOptional: row.isOptional }
  })
}

export interface LevelChanges {
  added: string[]
  removed: string[]
  renamed: { from: string; to: string }[]
  /** Levels whose "can be skipped" changed. */
  skippable: string[]
  reordered: boolean
}

/** What a save would change, by level name, so the author sees it before saving. */
export function levelChanges(
  saved: readonly ProjectLevel[],
  draft: readonly LevelRow[],
  word: (key: string) => string,
): LevelChanges {
  const was = new Map(saved.map((level) => [level.id, level]))
  const nameOfRow = (row: LevelRow) => row.label.trim() || word(row.key)
  const kept = draft.filter((row) => row.id && was.has(row.id))
  const savedOrder = [...saved].sort((a, b) => a.order - b.order).map((level) => level.id)
  const keptIds = new Set(kept.map((row) => row.id))
  const draftOrder = kept.map((row) => row.id)
  const savedKeptOrder = savedOrder.filter((id) => keptIds.has(id))

  const changes: LevelChanges = {
    added: draft.filter((row) => !row.id).map(nameOfRow),
    removed: saved
      .filter((level) => !draft.some((row) => row.id === level.id))
      .map((l) => levelName(l, word)),
    renamed: [],
    skippable: [],
    reordered: draftOrder.some((id, index) => id !== savedKeptOrder[index]),
  }
  for (const row of kept) {
    const before = was.get(row.id!)!
    const from = levelName(before, word)
    const to = nameOfRow(row)
    if (from !== to) changes.renamed.push({ from, to })
    if (before.isOptional !== row.isOptional) changes.skippable.push(to)
  }
  return changes
}

export const hasLevelChanges = (changes: LevelChanges) =>
  changes.added.length +
    changes.removed.length +
    changes.renamed.length +
    changes.skippable.length >
    0 || changes.reordered

/** The levels a refused save named, from the 409's body: `levels: [{ key, nodes }]`. */
export function conflictLevels(problem: unknown): { key: string; nodes: number }[] {
  const levels = (problem as { levels?: unknown } | null)?.levels
  if (!Array.isArray(levels)) return []
  return levels.flatMap((item: unknown) => {
    const { key, nodes } = (item ?? {}) as { key?: unknown; nodes?: unknown }
    return typeof key === 'string' && typeof nodes === 'number' ? [{ key, nodes }] : []
  })
}

/** The version a stale-save 409 carries. */
export function currentVersionOf(problem: unknown) {
  const version = (problem as { currentVersion?: unknown } | null)?.currentVersion
  return typeof version === 'string' ? version : null
}
