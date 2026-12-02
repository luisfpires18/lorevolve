import { formatChronologyPoint, isPlaced } from '../chronology/format'
import type { Chronology, ChronologyValue } from '../chronology/types'
import { t, tn } from '../i18n'
import { formatCount } from '../i18n/format'
import { Visibility, type ContentPublicationState } from '../publishing/types'
import type { Scene } from './types'
import { renamedOr, type StoryLevel } from './storyWords'

/** A level's words, when the page has read them: a level the author named is said with their word (#599). */
type Levels = readonly StoryLevel[]
const none: Levels = []

/**
 * Where a scene happens in the world, written by the shared chronology formatter - or null when the
 * scene is not placed in time. `placed` is false for a plain year written before the universe named
 * its eras, which is shown apart rather than guessed into one.
 *
 * Display only. Scenes are never sorted by this: a story is read in the order its author set.
 */
export function sceneWhen(chronology: Chronology, value: ChronologyValue | null) {
  if (!value || value.year === null) return null

  return {
    text: formatChronologyPoint(chronology, {
      year: value.year,
      month: value.month,
      day: value.day,
      eraId: value.eraId,
      monthId: value.monthId,
    }),
    placed: isPlaced(chronology, value.eraId),
  }
}

export function sceneCountLabel(count: number, levels: Levels = none) {
  return renamedOr(
    levels,
    'scene',
    tn('stories.scene.count', count, { n: formatCount(count) }),
    (level) => t('stories.levels.count', { level, n: formatCount(count) }),
  )
}

export function chapterCountLabel(count: number, levels: Levels = none) {
  return renamedOr(
    levels,
    'chapter',
    tn('stories.chapter.count', count, { n: formatCount(count) }),
    (level) => t('stories.levels.count', { level, n: formatCount(count) }),
  )
}

/** What a scene that belongs to no chapter is said to be in. A place on screen, not a chapter. */
export function unchaptered(levels: Levels = none) {
  return renamedOr(levels, 'chapter', t('stories.chapter.unchaptered'), (level) =>
    t('stories.levels.none', { level }),
  )
}

/**
 * "Chapter 3": presentation, from the chapter's position in the list. Never stored and never part of
 * the title, so reordering renumbers every chapter without touching a word the author wrote.
 */
export function chapterNumber(index: number, levels: Levels = none) {
  return renamedOr(levels, 'chapter', t('stories.chapter.number', { n: index + 1 }), (level) =>
    t('stories.levels.number', { level, n: index + 1 }),
  )
}

/** "Chapter 3: The Fall". */
export function chapterLabel(index: number, title: string, levels: Levels = none) {
  return renamedOr(
    levels,
    'chapter',
    t('stories.chapter.label', { n: index + 1, title }),
    (level) => t('stories.levels.label', { level, n: index + 1, title }),
  )
}

/** "Chapter 3", or "Unchaptered": where a scene sits, short enough for a chip. */
export function containerNumber(chapters: { id: string }[], chapterId: string | null) {
  if (chapterId === null) return unchaptered()
  const index = chapters.findIndex((chapter) => chapter.id === chapterId)
  return index < 0 ? unchaptered() : chapterNumber(index)
}

/**
 * "Arc 2": presentation, from the arc's position in the story's plot. Never stored and never part of the title, so
 * reordering renumbers every arc without touching a word the author wrote.
 */
export function arcNumber(index: number, levels: Levels = none) {
  return renamedOr(levels, 'arc', t('stories.arc.number', { n: index + 1 }), (level) =>
    t('stories.levels.number', { level, n: index + 1 }),
  )
}

/** "Arc 2: Fall of the King". */
export function arcLabel(index: number, title: string, levels: Levels = none) {
  return renamedOr(levels, 'arc', t('stories.arc.label', { n: index + 1, title }), (level) =>
    t('stories.levels.label', { level, n: index + 1, title }),
  )
}

export function beatCountLabel(count: number, levels: Levels = none) {
  return renamedOr(
    levels,
    'beat',
    tn('stories.beats.count', count, { n: formatCount(count) }),
    (level) => t('stories.levels.count', { level, n: formatCount(count) }),
  )
}

export function arcCountLabel(count: number) {
  return tn('stories.arc.countLabel', count, { n: formatCount(count) })
}

/** The container a scene is in, named the way the page names it. */
export function containerLabel(
  chapters: { id: string; title: string }[],
  chapterId: string | null,
) {
  if (chapterId === null) return unchaptered()
  const index = chapters.findIndex((chapter) => chapter.id === chapterId)
  return index < 0 ? unchaptered() : chapterLabel(index, chapters[index].title)
}

/** Whether anyone can read the story now; null until known, when no part claims to be public. */
export function isStoryPublic(state: ContentPublicationState | null | undefined) {
  return state
    ? state.visibility === Visibility.Public &&
        state.universeIsPublic &&
        state.publicSummary !== null
    : null
}

/** Whether the scene has a date or a point of view, so its card knows SceneStamp draws something. */
export function hasStamp(chronology: Chronology, scene: Scene) {
  return Boolean(sceneWhen(chronology, scene.chronology) || scene.pov)
}
