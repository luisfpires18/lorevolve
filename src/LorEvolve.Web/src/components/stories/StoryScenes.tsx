import { BookPlus, Layers } from 'lucide-react'
import { useI18n } from '../../i18n'
import { EmptyState } from '../EmptyState'
import { ContentPublication } from '../ContentPublication'
import {
  arcLabel,
  arcNumber,
  chapterCountLabel,
  sceneCountLabel,
  unchaptered as unchapteredLabel,
} from '../../stories/format'
import type { Scene } from '../../stories/types'
import type { storyPatches } from '../../stories/storyPatches'
import type { storyChapterMoves } from '../../stories/storyChapterMoves'
import type { storyRemovals } from '../../stories/storyRemovals'
import type { useStoryState } from '../../stories/useStoryState'
import { StorySceneCards } from './StorySceneCards'
import { StoryChapterSections, type StoryChapterSectionsProps } from './StoryChapterSections'
import { StoryGroupRow } from './StoryGroupRow'
import { NewButton } from '../NewButton'
import { QuietNote } from '../QuietNote'
import { Section } from '../Section'
import { FormMessage } from '../FormMessage'
import { LoadError } from '../LoadError'
import { StoryNodeDrawer } from './BeatNodes'
import { useEffect, useRef } from 'react'
import { useStoryLevels } from '../../stories/useStoryLevels'

/** The Scenes view: the toolbar, the story's scenes or chapters, and each arc with its chapters. */
export function StoryScenes(
  props: Omit<StoryChapterSectionsProps, 'group' | 'titleLevel'> &
    Pick<ReturnType<typeof useStoryState>, 'setArcForm'> &
    Pick<ReturnType<typeof storyPatches>, 'patchArc'> &
    Pick<ReturnType<typeof storyChapterMoves>, 'moveArc'> &
    Pick<ReturnType<typeof storyRemovals>, 'removeArc'> & {
      hasStructure: boolean
      isEmpty: boolean
      unchaptered: Scene[]
      message: string | null
    },
) {
  const {
    access,
    universe,
    story,
    scenes,
    hasStructure,
    isEmpty,
    unchaptered,
    groups,
    message,
    storyIsPublic,
    setChapterForm,
    setArcForm,
    setSceneForm,
    patchArc,
    moveArc,
    removeArc,
    nodes,
  } = props
  const { t } = useI18n()
  const { levels, hasArc, canArc, text } = useStoryLevels()

  // Back on Structure from another view of this story, the levels and nodes are read again (#599); the first visit
  // already has the page's own read.
  const loadedAtMount = useRef(nodes.tree !== null)
  const refreshNodes = nodes.refresh
  useEffect(() => {
    if (loadedAtMount.current) void refreshNodes()
  }, [refreshNodes])

  // Without an Arc level the chapters are the root list, whatever arcs an older story still holds.
  const arcGroups = hasArc ? groups.arcs : []
  const roots = hasArc
    ? groups.unarced
    : [...groups.unarced, ...groups.arcs.flatMap((entry) => entry.chapters)]

  // The toolbar's New scene sits at the thumb on a phone, as Lore's New does; the empty state's stays in its place.
  const newScene = (className?: string) => (
    <NewButton
      className={className}
      onClick={() => setSceneForm({ mode: 'new', chapterId: null })}
      data-testid="new-scene"
    >
      {text('new', 'scene', t('stories.page.newScene'))}
    </NewButton>
  )

  const newChapter = (
    <NewButton
      tone="secondary"
      icon={BookPlus}
      onClick={() => setChapterForm({ mode: 'new', arcId: null })}
      data-testid="new-chapter"
    >
      {text('new', 'chapter', t('stories.page.newChapter'))}
    </NewButton>
  )

  const newArc = canArc ? (
    <NewButton
      tone="secondary"
      icon={Layers}
      onClick={() => setArcForm({ mode: 'new' })}
      data-testid="new-arc"
    >
      {text('new', 'arc', t('stories.page.newArc'))}
    </NewButton>
  ) : null

  return (
    <section
      // No premise, no rail: the scenes take the width, as a Lore entry's view does without a picture.
      className={story.premise ? 'entry__layout' : 'entry__layout entry__layout--view'}
      data-picture={story.premise ? undefined : 'false'}
      aria-labelledby="story-scenes-heading"
    >
      <h2 className="visually-hidden" id="story-scenes-heading">
        {t('stories.page.structureHeading')}
      </h2>

      <div className="entry__main">
        {isEmpty ? null : (
          <>
            {/* The note on its own line, the buttons together under it, whatever the page's width (#658). */}
            <QuietNote spacing="hint" testId="story-order-note">
              {hasStructure
                ? t(hasArc ? 'stories.page.asideStructured' : 'stories.page.asideChapters')
                : t('stories.page.aside')}
            </QuietNote>
            {access.editContent ? (
              <div className="actions">
                {newArc}
                {newChapter}
                {newScene('lore__create')}
              </div>
            ) : null}
          </>
        )}

        {message ? <FormMessage testId="story-error">{message}</FormMessage> : null}
        {nodes.readFailed ? (
          <LoadError
            message={nodes.readFailed}
            onRetry={() => void nodes.refresh()}
            testId="story-levels-failed"
          />
        ) : null}
        {nodes.failed ? (
          <FormMessage testId="story-nodes-failed">{nodes.failed}</FormMessage>
        ) : null}

        {isEmpty ? (
          <EmptyState
            testId="scenes-empty"
            title={text('empty', 'scene', t('stories.page.empty.title'))}
            hint={t('stories.page.empty.hint')}
            action={
              access.editContent ? (
                <>
                  {newScene()}
                  {newChapter}
                  {newArc}
                </>
              ) : undefined
            }
          />
        ) : null}

        {!hasStructure && scenes.length > 0 ? (
          <ul className="types__list" data-testid="scene-list">
            <StorySceneCards {...props} container={scenes} titleLevel={3} />
          </ul>
        ) : null}

        {hasStructure && unchaptered.length > 0 ? (
          <Section
            rule={false}
            level={3}
            title={unchapteredLabel(levels)}
            titleId="unchaptered-heading"
            titleProps={{ tone: 'label', size: 'xs' }}
            testId="unchaptered"
          >
            <QuietNote spacing="hint">
              {t('stories.page.unchapteredHint', {
                scenes: sceneCountLabel(unchaptered.length, levels),
              })}
            </QuietNote>
            <ul className="types__list" data-testid="unchaptered-scenes">
              <StorySceneCards {...props} container={unchaptered} titleLevel={4} />
            </ul>
          </Section>
        ) : null}

        {roots.length > 0 || arcGroups.length > 0 ? (
          <ul className="types__list">
            <StoryChapterSections {...props} group={roots} titleLevel={3} />
            {arcGroups.map(({ arc, chapters: inArc }, index) => (
              <StoryGroupRow
                key={arc.id}
                noun="arc"
                id={arc.id}
                title={arc.title}
                index={index}
                count={arcGroups.length}
                titleLevel={3}
                number={arcNumber(index, levels)}
                label={arcLabel(index, arc.title, levels)}
                countLabel={inArc.length > 0 ? chapterCountLabel(inArc.length, levels) : undefined}
                summary={arc.description}
                empty={inArc.length > 0 ? undefined : t('stories.arc.empty')}
                words={{
                  add: text('add', 'chapter', t('stories.arc.addChapter')),
                  edit: text('edit', 'arc', t('stories.arc.edit')),
                  editLabel: text(
                    'editLabel',
                    'arc',
                    t('stories.arc.editLabel', { label: arcLabel(index, arc.title) }),
                    { label: arcLabel(index, arc.title, levels) },
                  ),
                  more: text(
                    'more',
                    'arc',
                    t('stories.arc.moreActions', { label: arcLabel(index, arc.title) }),
                    { label: arcLabel(index, arc.title, levels) },
                  ),
                  delete: text('delete', 'arc', t('stories.arc.delete')),
                }}
                onMove={(by) => void moveArc(arc, by)}
                onAdd={() => setChapterForm({ mode: 'new', arcId: arc.id })}
                onEdit={() => setArcForm({ mode: 'edit', arc, index })}
                onDelete={() => void removeArc(arc, index)}
                startsOpen={index === 0}
                publication={
                  access.publish ? (
                    <ContentPublication
                      universeId={universe.id}
                      kind="arc"
                      id={arc.id}
                      name={arc.title}
                      placement="bar"
                      part={{
                        storyId: story.id,
                        visibility: arc.visibility,
                        storyIsPublic,
                        onChange: (visibility) => patchArc(arc.id, visibility),
                      }}
                    />
                  ) : null
                }
              >
                <ul className="types__list">
                  <StoryChapterSections {...props} group={inArc} titleLevel={4} />
                </ul>
              </StoryGroupRow>
            ))}
          </ul>
        ) : null}

        <StoryNodeDrawer nodes={nodes} scenes={scenes} />
      </div>

      {story.premise ? (
        <aside className="entry__rail" aria-label={t('stories.page.railLabel')}>
          <p className="erapanel__description prose" data-testid="story-premise">
            {story.premise}
          </p>
        </aside>
      ) : null}
    </section>
  )
}
