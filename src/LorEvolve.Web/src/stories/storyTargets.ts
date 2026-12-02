import type { MoveTarget } from '../components/SceneCard'
import { arcNumber } from './format'
import type { chapterGroups, chapterNumbers } from './structure'
import type { StoryLevel } from './storyWords'

/**
 * Where a scene may move to (its "Move to" items): Unchaptered first, then every chapter in page order, each named by
 * its place and, inside an arc, the arc's number. None while the story has no chapters.
 */
export function storyTargets({
  hasChapters,
  groups,
  numbers,
  arcIndex,
  levels,
}: {
  hasChapters: boolean
  groups: ReturnType<typeof chapterGroups>
  numbers: ReturnType<typeof chapterNumbers>
  arcIndex: (arcId: string | null) => number
  levels?: readonly StoryLevel[]
}): MoveTarget[] {
  if (!hasChapters) return []
  return [
    { chapterId: null, chapter: null },
    ...[...groups.unarced, ...groups.arcs.flatMap((entry) => entry.chapters)].map((chapter) => ({
      chapterId: chapter.id,
      chapter: { index: (numbers.get(chapter.id) ?? 1) - 1, title: chapter.title },
      arc:
        chapter.plotArcId && arcIndex(chapter.plotArcId) >= 0
          ? arcNumber(arcIndex(chapter.plotArcId), levels)
          : null,
    })),
  ]
}
