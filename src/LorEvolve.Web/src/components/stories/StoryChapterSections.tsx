import { ArrowRightLeft } from 'lucide-react'
import { useI18n } from '../../i18n'
import { ActionMenuItem } from '../ActionMenu'
import { arcLabel, chapterLabel, chapterNumber, sceneCountLabel } from '../../stories/format'
import { scenesIn } from '../../stories/structure'
import { useStoryLevels } from '../../stories/useStoryLevels'
import type { Chapter, Scene } from '../../stories/types'
import type { storyChapterMoves } from '../../stories/storyChapterMoves'
import type { storyRemovals } from '../../stories/storyRemovals'
import type { useStoryState } from '../../stories/useStoryState'
import type { chapterGroups } from '../../stories/structure'
import { StoryGroupRow } from './StoryGroupRow'
import { StorySceneCards, type StorySceneCardsProps } from './StorySceneCards'

/** An arc a chapter may move into, or no arc at all when `id` is null, named as the menu reads it. */
interface ArcTarget {
  id: string | null
  label: string
  /** The arc's place, from 1, for a renamed level's "Move to {level} {n}". */
  number: number
}

export type StoryChapterSectionsProps = StorySceneCardsProps &
  Pick<ReturnType<typeof useStoryState>, 'setChapterForm'> &
  Pick<ReturnType<typeof storyChapterMoves>, 'moveChapter' | 'moveChapterArc'> &
  Pick<ReturnType<typeof storyRemovals>, 'removeChapter'> & {
    scenes: Scene[]
    opensOn: string | null
    arcIndex: (arcId: string | null) => number
    groups: ReturnType<typeof chapterGroups>
  }

/** Chapters as rows of a types list, each with its scenes. */
export function StoryChapterSections(
  props: StoryChapterSectionsProps & { group: Chapter[]; titleLevel: 3 | 4 },
) {
  const {
    group,
    titleLevel,
    scenes,
    opensOn,
    arcIndex,
    groups,
    setSceneForm,
    setChapterForm,
    moveChapter,
    moveChapterArc,
    removeChapter,
  } = props
  const { t } = useI18n()
  const { levels, hasArc, text } = useStoryLevels()

  /** Every place a chapter may move to but the one it is in: each other arc, and no arc. */
  function arcTargets(chapter: Chapter): ArcTarget[] {
    const current =
      chapter.plotArcId !== null && arcIndex(chapter.plotArcId) >= 0 ? chapter.plotArcId : null
    if (!hasArc) return []
    return [
      ...groups.arcs
        .map((entry, index) => ({
          id: entry.arc.id,
          label: arcLabel(index, entry.arc.title, levels),
          number: index + 1,
        }))
        .filter((target) => target.id !== current),
      ...(current === null ? [] : [{ id: null, label: '', number: 0 }]),
    ]
  }

  return group.map((chapter, index) => {
    const inside = scenesIn(scenes, chapter.id)
    return (
      <StoryGroupRow
        key={chapter.id}
        noun="chapter"
        id={chapter.id}
        title={chapter.title}
        index={index}
        count={group.length}
        titleLevel={titleLevel}
        number={chapterNumber(index, levels)}
        label={chapterLabel(index, chapter.title, levels)}
        countLabel={inside.length > 0 ? sceneCountLabel(inside.length, levels) : undefined}
        summary={chapter.summary}
        empty={inside.length > 0 ? undefined : t('stories.chapter.empty')}
        words={{
          add: text('add', 'scene', t('stories.chapter.addScene')),
          edit: text('edit', 'chapter', t('stories.chapter.edit')),
          editLabel: text(
            'editLabel',
            'chapter',
            t('stories.chapter.editLabel', { label: chapterLabel(index, chapter.title) }),
            { label: chapterLabel(index, chapter.title, levels) },
          ),
          more: text(
            'more',
            'chapter',
            t('stories.chapter.moreActions', { label: chapterLabel(index, chapter.title) }),
            { label: chapterLabel(index, chapter.title, levels) },
          ),
          delete: text('delete', 'chapter', t('stories.chapter.delete')),
        }}
        menuItems={arcTargets(chapter).map((target) => (
          <ActionMenuItem
            icon={ArrowRightLeft}
            key={target.id ?? 'no-arc'}
            onClick={() => void moveChapterArc(chapter, target.id)}
            testId="chapter-move-to-arc"
          >
            {target.id === null
              ? text('moveOut', 'arc', t('stories.chapter.moveOutOfArc'))
              : text('moveTo', 'arc', t('stories.chapter.moveToArc', { label: target.label }), {
                  n: target.number,
                })}
          </ActionMenuItem>
        ))}
        onMove={(by) => void moveChapter(chapter, by)}
        onAdd={() => setSceneForm({ mode: 'new', chapterId: chapter.id })}
        onEdit={() => setChapterForm({ mode: 'edit', chapter, index })}
        onDelete={() => void removeChapter(chapter, index)}
        startsOpen={chapter.id === opensOn}
      >
        <ul className="types__list" data-testid="chapter-scenes">
          <StorySceneCards {...props} container={inside} titleLevel={titleLevel === 4 ? 5 : 4} />
        </ul>
      </StoryGroupRow>
    )
  })
}
