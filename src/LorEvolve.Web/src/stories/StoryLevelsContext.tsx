import type { ReactNode } from 'react'
import { NO_LEVELS, StoryLevelsContext } from './useStoryLevels'
import type { StoryLevel } from './storyWords'

/** The story's levels, read once by `StoryPage`. While unread (or on the Manuscript view) every word stays the built-in one. */
export function StoryLevelsProvider({
  levels,
  children,
}: {
  levels: readonly StoryLevel[] | undefined
  children: ReactNode
}) {
  return (
    <StoryLevelsContext.Provider value={levels ?? NO_LEVELS}>
      {children}
    </StoryLevelsContext.Provider>
  )
}
