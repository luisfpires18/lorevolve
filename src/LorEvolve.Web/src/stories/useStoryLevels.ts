import { createContext, useContext } from 'react'
import { t } from '../i18n'
import type { Vars } from '../i18n/core'
import { canUseArc, hasArc, renamedOr, type StoryLevel } from './storyWords'

/** The generic templates under `stories.levels`, for a level the author has named. */
export type LevelText =
  | 'new'
  | 'add'
  | 'edit'
  | 'editLabel'
  | 'more'
  | 'delete'
  | 'empty'
  | 'moveOut'
  | 'remove'
  | 'drawerNew'
  | 'drawerEdit'
  | 'number'
  | 'label'
  | 'none'
  | 'suggesting'

const NO_LEVELS: readonly StoryLevel[] = []
/** Null: the levels are unread (loading, failed, or the Manuscript view). */
export const StoryLevelsContext = createContext<readonly StoryLevel[] | null>(null)

/** The story's levels from `StoryLevelsProvider`; outside it every word stays the built-in one. */
export function useStoryLevels() {
  const read = useContext(StoryLevelsContext)
  const levels = read ?? NO_LEVELS
  return {
    levels,
    /** Existing arcs stay grouped unless a read confirmed Arc is gone. */
    hasArc: hasArc(levels),
    /** Arc controls need a read that confirmed the Arc level. */
    canArc: canUseArc(read),
    /** The `kind` template with the level's label, or `fallback` (today's string) when the level has no label. */
    text: (kind: LevelText, key: string, fallback: string, vars?: Vars) =>
      renamedOr(levels, key, fallback, (level) => t(`stories.levels.${kind}`, { level, ...vars })),
  }
}
