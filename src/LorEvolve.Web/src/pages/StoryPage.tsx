import { useCallback } from 'react'
import { useUniverseAccess } from '../universes/access'
import { Link, useLocation, useNavigate, useOutletContext, useParams } from 'react-router-dom'
import { useI18n } from '../i18n'
import { isStoryPublic, unchaptered as unchapteredLabel } from '../stories/format'
import { storyTargets } from '../stories/storyTargets'
import { useStoryNodes } from '../stories/useStoryNodes'
import { StoryLevelsProvider } from '../stories/StoryLevelsContext'
import { chapterChoices, chapterGroups, chapterNumbers, scenesIn } from '../stories/structure'
import type { WorkspaceContext } from './UniverseWorkspace'
import { projectPath } from '../projects/sections'
import { useStoryState, type StoryViewName } from '../stories/useStoryState'
import { useStoryLoad } from '../stories/useStoryLoad'
import { useStoryArrival } from '../stories/useStoryArrival'
import { storyPatches } from '../stories/storyPatches'
import { storySceneMoves } from '../stories/storySceneMoves'
import { storyChapterMoves } from '../stories/storyChapterMoves'
import { storyRemovals } from '../stories/storyRemovals'
import { StoryHeader } from '../components/stories/StoryHeader'
import { StoryBar } from '../components/stories/StoryBar'
import { ManuscriptPanel } from '../components/ManuscriptPanel'
import { ContentPublication } from '../components/ContentPublication'
import { StoryScenes } from '../components/stories/StoryScenes'
import { StoryForms } from '../components/stories/StoryForms'
import { LoadError } from '../components/LoadError'
import { ReadGate } from '../components/ReadGate'
import { EmptyState } from '../components/EmptyState'
import { Announce } from '../components/Announce'
import { useAuth } from '../auth/useAuth'
import { Callout } from '../components/Callout'

/**
 * A story's page, one per story. Moving between its views keeps the page and everything read for it; moving to
 * another story - a search result in another story, say - starts a new page, so nothing on screen for one story (the
 * story itself while the next is read, a message, a pending focus) is ever shown under the other's address, and a link
 * that lands on a scene lands once the story it is in is on screen.
 */
export default function StoryPage({ view = 'scenes' }: { view?: StoryViewName }) {
  const { storyId } = useParams<{ storyId: string }>()
  return <StoryView key={storyId} view={view} />
}

/**
 * One story, told in the order its author sets: arcs, the chapters in each, and the scenes in each chapter (ADR 0070).
 *
 * The page has two views under one header: Scenes, at the story's own address, and Manuscript, at `/manuscript/:sceneId`.
 * Both read the same story, once, so moving between them costs nothing and the header never changes. Neither read
 * carries prose: the Manuscript view reads one scene's text when that scene is opened.
 *
 * The header is deliberately short, because on a phone every line of it stands between the author and the work: the
 * title, one line of facts, the premise on Scenes alone - the story's home - and one bar holding the views and the
 * story's own Edit and Delete. Each view then opens with its own tools, or with one empty state holding the one way to
 * begin.
 *
 * Arcs and chapters are optional. A story without any is one list of scenes, exactly as before chapters existed.
 * Once it has some, the page reads Unchaptered first - a holding area, shown only while it holds a scene - then the
 * chapters in no arc, then each arc in order with its own chapters. Move up and Move down stay inside a scene's chapter,
 * and inside a chapter's arc; Move to… takes either elsewhere. A chapter's number is its position in its arc, drawn here
 * and never stored. A scene's beats are its own, edited in its drawer.
 *
 * No order is chronology. Each scene may say where it happens in the world, and that is shown on the scene, but nothing
 * on this page sorts, groups or warns by it: a story that opens on the aftermath and flashes back to a childhood is
 * exactly as valid as one told straight through.
 */
function StoryView({ view }: { view: StoryViewName }) {
  const { t, tx } = useI18n()
  const access = useUniverseAccess()
  const { user } = useAuth()
  const { universe, chronology, refreshProjects } = useOutletContext<WorkspaceContext>()
  const { storyId, sceneId } = useParams<{ storyId: string; sceneId?: string }>()
  const navigate = useNavigate()
  const location = useLocation()

  const base = useStoryState()
  const { state, setState, stale, sent, announcement, setReloads, raised, setRaised, publication } =
    base
  const message = raised?.at === location.pathname ? raised.text : null
  useStoryLoad({ ...base, universe, storyId, access })
  useStoryArrival({ ...base, view, location })
  // The story's levels and custom nodes (#599): one read for the whole page, passed down.
  const nodes = useStoryNodes(storyId!)
  const refreshNodes = nodes.refresh

  const reload = useCallback(() => {
    setReloads((count) => count + 1)
    void refreshNodes()
  }, [refreshNodes])

  const retry = useCallback(() => {
    setState({ kind: 'loading' })
    setReloads((count) => count + 1)
  }, [])

  function setMessage(text: string | null) {
    setRaised(text === null ? null : { at: location.pathname, text })
  }

  if (state.kind !== 'ready') {
    return (
      <ReadGate
        load={state}
        loading={{ text: t('stories.page.opening') }}
        error={{
          message: t('stories.page.loadError'),
          onRetry: retry,
          retryLabel: t('stories.page.retry'),
          testId: 'story-load-error',
        }}
        missing={
          <EmptyState
            testId="story-missing"
            title={t('stories.page.missing.title')}
            hint={tx('stories.page.missing.hint', {
              link: (
                <Link to={`/app/universes/${universe.id}/writing`}>
                  {t('stories.page.missing.back')}
                </Link>
              ),
            })}
          />
        }
      >
        {() => null}
      </ReadGate>
    )
  }

  const story = state.value
  const { arcs, chapters, scenes } = story
  const hasChapters = chapters.length > 0
  const hasStructure = hasChapters || arcs.length > 0
  const isEmpty = !hasStructure && scenes.length === 0
  const unchaptered = scenesIn(scenes, null)
  const groups = chapterGroups(arcs, chapters)
  // The story opens on its first arc and the first chapter on the page, so a folded story still shows where it starts.
  const opensOn = (groups.unarced[0] ?? groups.arcs[0]?.chapters[0])?.id ?? null
  const numbers = chapterNumbers(arcs, chapters)
  const labels = new Map(chapterChoices(arcs, chapters).map((choice) => [choice.id, choice.label]))
  // The story's project views since #194; the old story address redirects there.
  const storyPath = projectPath(story.id, '', universe.id)
  // The universe's one timeline, narrowed to this story: its dated scenes and the moments linked to it.
  const timelinePath = `/app/universes/${universe.id}/timeline?story=${story.id}`

  /** A chapter as a reader finds it: "Chapter 2: Ashes", or "Arc 1, Chapter 2: Ashes" inside an arc. */
  const containerName = (chapterId: string | null) =>
    chapterId === null ? unchapteredLabel() : (labels.get(chapterId) ?? unchapteredLabel())

  const arcIndex = (arcId: string | null) =>
    groups.arcs.findIndex((entry) => entry.arc.id === arcId)

  const levels = nodes.tree?.levels
  const targets = storyTargets({ hasChapters, groups, numbers, arcIndex, levels })

  const patches = storyPatches({ setState })
  const { patchScene } = patches

  const storyPublication = publication?.storyId === story.id ? publication : null
  const storyIsPublic = isStoryPublic(storyPublication?.state)

  const sceneMoves = storySceneMoves({
    ...base,
    ...patches,
    t,
    universe,
    reload,
    setMessage,
    story,
    scenes,
    hasChapters,
    containerName,
  })

  const chapterMoves = storyChapterMoves({
    ...base,
    ...patches,
    t,
    universe,
    reload,
    setMessage,
    story,
    chapters,
    groups,
    arcIndex,
  })

  const removals = storyRemovals({
    ...base,
    t,
    tx,
    universe,
    refreshProjects,
    navigate,
    reload,
    setMessage,
    story,
    arcs,
    chapters,
    scenes,
    hasChapters,
    groups,
    canErase: access.permanentlyDelete,
    accountId: user?.id,
  })

  const shared = {
    ...base,
    access,
    universe,
    chronology,
    story,
    arcs,
    chapters,
    scenes,
    groups,
    targets,
    storyIsPublic,
    opensOn,
    arcIndex,
    hasChapters,
    hasStructure,
    isEmpty,
    unchaptered,
    message,
    storyPath,
    timelinePath,
    storyPublication,
    reload,
    nodes,
    ...patches,
    ...sceneMoves,
    ...chapterMoves,
    ...removals,
  }

  return (
    <StoryLevelsProvider levels={view === 'manuscript' ? undefined : levels}>
      <article className={`story story--${view}`} data-testid="story-page">
        <StoryHeader {...shared} view={view}>
          <StoryBar {...shared} />
        </StoryHeader>

        {sent ? (
          <Callout look="callout" as="p" role="status" testId="suggestion-sent">
            {t('stories.page.sent')}
          </Callout>
        ) : null}

        {stale ? (
          <LoadError
            message={t('stories.page.stale')}
            onRetry={reload}
            retryLabel={t('stories.page.staleRetry')}
            testId="story-stale"
          />
        ) : null}

        {view === 'manuscript' ? (
          <ManuscriptPanel
            universeId={universe.id}
            story={story}
            chronology={chronology}
            sceneId={sceneId}
            onEditScene={(scene) => base.setSceneForm({ mode: 'edit', scene })}
            onSuggestScene={(scene) => base.setSceneForm({ mode: 'suggest', scene })}
            onSceneChanged={reload}
            onSceneSaved={(saved) => patchScene(saved.id, saved)}
            manuscriptPublication={(scene) =>
              access.publish ? (
                <ContentPublication
                  universeId={universe.id}
                  kind="manuscript"
                  id={scene.id}
                  name={scene.title}
                  placement="bar"
                  part={{
                    storyId: story.id,
                    visibility: scene.manuscriptVisibility,
                    storyIsPublic,
                    onChange: (manuscriptVisibility) =>
                      patchScene(scene.id, { manuscriptVisibility }),
                  }}
                />
              ) : null
            }
          />
        ) : (
          <StoryScenes {...shared} />
        )}

        <Announce testId="story-announcer">{announcement}</Announce>

        <StoryForms {...shared} />
      </article>
    </StoryLevelsProvider>
  )
}
