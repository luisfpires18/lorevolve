import { ManuscriptPanel } from '../ManuscriptPanel'
import { ContentPublication } from '../ContentPublication'
import type { Chronology } from '../../chronology/types'
import type { storyPatches } from '../../stories/storyPatches'
import type { StoryDetail } from '../../stories/types'
import type { useStoryState } from '../../stories/useStoryState'

/** The story's Manuscript view: one scene's text, with the scene's own publication control in its bar. */
export function StoryManuscript({
  universe,
  chronology,
  story,
  sceneId,
  canPublish,
  storyIsPublic,
  setSceneForm,
  patchScene,
  reload,
}: {
  universe: { id: string }
  chronology: Chronology
  story: StoryDetail
  sceneId: string | undefined
  canPublish: boolean
  storyIsPublic: boolean | null
  reload: () => void
} & Pick<ReturnType<typeof useStoryState>, 'setSceneForm'> &
  Pick<ReturnType<typeof storyPatches>, 'patchScene'>) {
  return (
    <ManuscriptPanel
      universeId={universe.id}
      story={story}
      chronology={chronology}
      sceneId={sceneId}
      onEditScene={(scene) => setSceneForm({ mode: 'edit', scene })}
      onSuggestScene={(scene) => setSceneForm({ mode: 'suggest', scene })}
      onSceneChanged={reload}
      onSceneSaved={(saved) => patchScene(saved.id, saved)}
      manuscriptPublication={(scene) =>
        canPublish ? (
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
              onChange: (manuscriptVisibility) => patchScene(scene.id, { manuscriptVisibility }),
            }}
          />
        ) : null
      }
    />
  )
}
