import { useId, type ReactNode } from 'react'
import { useI18n } from '../i18n'
import { DisclosureButton } from './DisclosureButton'
import { Fact } from './Fact'
import { FactList } from './FactList'
import { useFold } from './fold'
import type { Surface } from './SceneContext'
import { useStoryLevels } from '../stories/useStoryLevels'
import { storyWord } from '../stories/storyWords'
import type { SceneBeat } from '../stories/types'
import { HeadingCount } from './HeadingCount'

/**
 * The scene's beats, in order (ADR 0070): each step a fact, its note beside it. Nothing when it has none - a scene needs
 * no beat. Folded like the rest of a story, so a scene of twenty beats stays one line until it is asked for. Edited in
 * the scene's own drawer.
 */
export function SceneBeatList({
  beats,
  testId,
  renderBeat,
}: {
  beats: SceneBeat[]
  testId: Surface
  /** Drawn under each beat's note: the scene card's nodes of a custom level (#599). Absent elsewhere. */
  renderBeat?: (beat: SceneBeat) => ReactNode
}) {
  const { t } = useI18n()
  const { levels } = useStoryLevels()
  const labelId = useId()
  const {
    open: foldOpen,
    setOpen: setFoldOpen,
    ref: foldRef,
    bodyId: foldBodyId,
  } = useFold<HTMLDivElement>()
  if (beats.length === 0) return null

  const word = storyWord(levels, 'beat')
  const label = word ?? t('stories.scene.beatsFoldLabel')
  return (
    <Fact
      ref={foldRef}
      name={
        <span id={labelId}>
          <DisclosureButton
            tone="text"
            size="sm"
            expanded={foldOpen}
            controls={foldBodyId}
            aria-label={
              foldOpen
                ? t('stories.page.fold.collapseLabel', { label })
                : t('stories.page.fold.expandLabel', { label })
            }
            title={foldOpen ? t('stories.page.fold.collapse') : t('stories.page.fold.expand')}
            onToggle={() => setFoldOpen(!foldOpen)}
            expandedLabel={t('stories.page.fold.collapse')}
            data-testid={`${testId}-beats-toggle`}
          >
            {t('stories.page.fold.expand')}
          </DisclosureButton>{' '}
          {word ?? t('stories.scene.beats')} <HeadingCount n={beats.length} look="pill" />
        </span>
      }
    >
      <FactList
        look="inline"
        id={foldBodyId}
        aria-labelledby={labelId}
        hidden={!foldOpen}
        data-fold={foldBodyId}
        testId={`${testId}-beats`}
      >
        {beats.map((beat) => (
          <Fact key={beat.id} name={<bdi>{beat.title}</bdi>} testId={`${testId}-beat`}>
            {beat.note}
            {renderBeat?.(beat)}
          </Fact>
        ))}
      </FactList>
    </Fact>
  )
}
