import { createContext, useContext } from 'react'
import { t } from '../i18n'
import type { Vars } from '../i18n/core'
import { hasArc, renamedOr, type StoryLevel } from './storyWords'

/** The generic templates under `stories.levels`, for a level the author has named. */
export type LevelText =
  | 'new'
  | 'add'
  | 'edit'
  | 'editLabel'
  | 'more'
  | 'delete'
  | 'moveTo'
  | 'moveOut'
  | 'remove'
  | 'drawerNew'
  | 'drawerEdit'
  | 'number'
  | 'label'

export const NO_LEVELS: readonly StoryLevel[] = []
export const StoryLevelsContext = createContext<readonly StoryLevel[]>(NO_LEVELS)

/** The story's levels from `StoryLevelsProvider`; outside it every word stays the built-in one. */
export function useStoryLevels() {
  const levels = useContext(StoryLevelsContext)
  return {
    levels,
    hasArc: hasArc(levels),
    /** The `kind` template with the level's label, or `fallback` (today's string) when the level has no label. */
    text: (kind: LevelText, key: string, fallback: string, vars?: Vars) =>
      renamedOr(levels, key, fallback, (level) => t(`stories.levels.${kind}`, { level, ...vars })),
  }
}
