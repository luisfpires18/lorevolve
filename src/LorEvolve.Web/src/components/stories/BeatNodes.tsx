import { useI18n } from '../../i18n'
import { useUniverseAccess } from '../../universes/access'
import { nameOf } from '../../projectEntities/levelWords'
import { nodePath } from '../../stories/nodePath'
import type { StoryNodes } from '../../stories/useStoryNodes'
import type { Scene, SceneBeat } from '../../stories/types'
import { OutlineBranch } from '../projectEntities/OutlineBranch'
import { NodeEditor } from '../projectEntities/NodeEditor'
import { NewButton } from '../NewButton'

/**
 * One beat's nodes of the story's custom levels (#599), drawn under the beat on its scene card: the same outline rows as
 * a project's (`OutlineBranch`, scoped to this beat) and an Add button per level a beat may hold. A reader sees the rows
 * and no tools. Nothing at all for a story without custom levels. The opened node's drawer is `StoryNodeDrawer`.
 */
export function BeatNodes({ nodes, beat }: { nodes: StoryNodes; beat: SceneBeat }) {
  const { t } = useI18n()
  const canEdit = useUniverseAccess().editContent
  const { tree, names, beatLevels, busy, setEditing, run, add, remove } = nodes
  if (!tree || beatLevels.length === 0) return null

  return (
    <div className="beatnodes" data-testid={`story-beat-nodes-${beat.id}`}>
      <OutlineBranch
        parentId={null}
        projectId={nodes.storyId}
        tree={tree}
        names={names}
        rootBeatId={beat.id}
        readOnly={!canEdit}
        busy={busy}
        setEditing={setEditing}
        run={run}
        add={add}
        remove={remove}
      />
      {canEdit
        ? beatLevels.map((level) => (
            <NewButton
              key={level}
              tone="secondary"
              disabled={busy}
              data-testid={`story-beat-add-${level}-${beat.id}`}
              onClick={() => add(level, null, beat.id)}
            >
              {t('projects.structure.add', { level: names(level) })}
            </NewButton>
          ))
        : null}
    </div>
  )
}

/**
 * The drawer for the story node being edited (#599), drawn once for the page rather than inside a beat's fold, with the
 * `where` line naming its scene, its beat and the nodes above it.
 */
export function StoryNodeDrawer({ nodes, scenes }: { nodes: StoryNodes; scenes: Scene[] }) {
  const { t } = useI18n()
  const { tree, names, editing, setEditing, refresh } = nodes
  const node = editing ? tree?.nodes.find((candidate) => candidate.id === editing) : undefined
  if (!tree || !node) return null
  const scene = scenes.find((candidate) => candidate.beats.some((beat) => beat.id === node.beatId))
  const beat = scene?.beats.find((candidate) => candidate.id === node.beatId)
  const close = () => setEditing(null)

  return (
    <NodeEditor
      key={node.id}
      projectId={nodes.storyId}
      nodeId={node.id}
      levelName={names}
      panels={[]}
      where={
        scene && beat
          ? t('stories.sceneForm.nodes.where', {
              path: nodePath(tree, node, scene.title, beat.title, (above) =>
                nameOf(above, names),
              ).join(', '),
            })
          : undefined
      }
      onClose={close}
      onSaved={() => {
        close()
        void refresh()
      }}
    />
  )
}
