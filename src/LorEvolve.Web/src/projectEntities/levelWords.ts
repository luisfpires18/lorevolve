import { t } from '../i18n'
import { levelName, type ProjectLevel } from './levelRows'

/**
 * The words for each structure level (#290). The only part of the outline a later format issue grows: #291 adds
 * season and episode, #292 segment and shot, #294 issue, chapter, page and panel. An unknown level shows its own word.
 */
const LEVEL_WORDS: Record<string, () => string> = {
  arc: () => t('projects.structure.levels.arc'),
  season: () => t('projects.structure.levels.season'),
  episode: () => t('projects.structure.levels.episode'),
  act: () => t('projects.structure.levels.act'),
  sequence: () => t('projects.structure.levels.sequence'),
  scene: () => t('projects.structure.levels.scene'),
  beat: () => t('projects.structure.levels.beat'),
  issue: () => t('projects.structure.levels.issue'),
  chapter: () => t('projects.structure.levels.chapter'),
  page: () => t('projects.structure.levels.page'),
  panel: () => t('projects.structure.levels.panel'),
  segment: () => t('projects.structure.levels.segment'),
  shot: () => t('projects.structure.levels.shot'),
}

export const levelWord = (level: string) => LEVEL_WORDS[level]?.() ?? level

/** What a tree's level is called. `atStart` is for a name that opens a line or a heading. */
export type LevelName = (key: string, atStart?: boolean) => string

export const capital = (text: string) => text.charAt(0).toUpperCase() + text.slice(1)

/**
 * The author's label as entered, else the built-in word (the key itself when unknown). Only the built-in word is
 * capitalized at the start.
 */
export const levelNames =
  (levels: readonly Pick<ProjectLevel, 'key' | 'label'>[]): LevelName =>
  (key, atStart) => {
    const word = (of: string) => (atStart ? capital(levelWord(of)) : levelWord(of))
    const level = levels.find((candidate) => candidate.key === key)
    return level ? levelName(level, word) : word(key)
  }

export const nameOf = (
  node: { level: string; title: string | null },
  name: LevelName = levelNames([]),
) => {
  if (node.title !== null) return node.title
  const word = name(node.level)
  const text = t('projects.structure.untitled', { level: word })
  // Some languages lead with the level ("{level} sem título"), where an author's label must keep its own case.
  return text.startsWith(word) ? name(node.level, true) + text.slice(word.length) : capital(text)
}
