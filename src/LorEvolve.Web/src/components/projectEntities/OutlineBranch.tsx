import type { ReactNode } from 'react'
import { ActionMenuItem } from '../ActionMenu'
import { CanonBadge } from '../CanonBadge'
import { TypeRow } from '../TypeRow'
import { TypeRowActions } from '../TypeRowActions'
import { useFold } from '../fold'
import {
  addableLevels,
  beatMoveTargets,
  childrenOf,
  moveNode,
  moveTargets,
  type ProjectNodeSummary,
  type ProjectStructureTree,
} from '../../projectEntities/structure'
import { capital, levelNames, nameOf } from '../../projectEntities/levelWords'
import { t, useI18n } from '../../i18n'
import type { Dispatch, SetStateAction } from 'react'
import { NewButton } from '../NewButton'
import { FolderInput } from 'lucide-react'

type OutlineBranchProps = {
  parentId: string | null
  depth?: number
  projectId: string
  tree: ProjectStructureTree
  /** What each level is called; the tree's own names when absent. */
  names?: (key: string) => string
  /** Lists only the roots that hang under this Beat (a story's nodes, #616); every root of the tree when absent. */
  rootBeatId?: string
  /** Shows the tree without Add, move, edit or delete, for a reader. */
  readOnly?: boolean
  busy: boolean
  setEditing: Dispatch<SetStateAction<string | null>>
  run: (work: () => Promise<unknown>) => void
  add: (level: string, parentId: string | null, beatId?: string) => void
  remove: (current: ProjectStructureTree, node: ProjectNodeSummary) => Promise<void>
}

/** The nodes under one parent as a types list, each with its tools, and its own nodes below it. */
export function OutlineBranch(props: OutlineBranchProps): ReactNode {
  const { parentId, tree, rootBeatId } = props
  const names = props.names ?? levelNames(tree.levels)
  const nodes =
    parentId === null && rootBeatId !== undefined
      ? childrenOf(tree, null).filter((node) => node.beatId === rootBeatId)
      : childrenOf(tree, parentId)
  if (nodes.length === 0) return null
  return (
    <ul className="types__list" data-testid={`project-outline-list-${parentId ?? 'root'}`}>
      {nodes.map((node, index) => (
        <OutlineNode
          key={node.id}
          {...props}
          names={names}
          node={node}
          index={index}
          count={nodes.length}
        />
      ))}
    </ul>
  )
}

/**
 * One node: its number, name, level and summary, its tools, and its own nodes below it. A node that may hold others
 * folds them, open to start with; a node that may not has no fold.
 */
function OutlineNode({
  node,
  index,
  count,
  ...props
}: OutlineBranchProps & {
  names: (key: string) => string
  node: ProjectNodeSummary
  index: number
  count: number
}) {
  const {
    parentId,
    depth = 0,
    projectId,
    tree,
    names,
    readOnly,
    busy,
    setEditing,
    run,
    add,
    remove,
  } = props
  // A root of a Beat's list stays under that Beat when it moves.
  const beatId = parentId === null ? props.rootBeatId : undefined
  useI18n()
  const { open, setOpen, ref, bodyId } = useFold<HTMLLIElement>(true)
  const levels = addableLevels(tree, node.level)
  const leaf = levels.length === 0
  const name = nameOf(node, names)

  // A story node moves only inside its own Beat: to its top or its nodes; another beat's are never offered.
  const targets =
    props.rootBeatId === undefined
      ? moveTargets(tree, node)
      : beatMoveTargets(tree, node, props.rootBeatId)
  const moves = targets.map((target) => (
    <ActionMenuItem
      icon={FolderInput}
      key={target?.id ?? 'root'}
      disabled={busy}
      testId={`project-node-move-${node.id}-${target?.id ?? 'root'}`}
      onClick={() =>
        // Moved to the end of its new list; the server clamps the place. The API reads it as an Int32, so its
        // largest value: MAX_SAFE_INTEGER does not bind and the move was refused.
        run(() =>
          moveNode(projectId, node.id, {
            place: 2_147_483_647,
            parentId: target?.id ?? null,
            beatId: target ? undefined : props.rootBeatId,
          }),
        )
      }
    >
      {target
        ? t('projects.structure.moveTo', { name: nameOf(target, names) })
        : t('projects.structure.moveToTop')}
    </ActionMenuItem>
  ))

  return (
    <TypeRow
      ref={ref}
      testId={`project-node-${node.id}`}
      name={name}
      // A node that holds others reads as it always did, its number first: "1: Act One".
      heading={{
        level: Math.min(3 + depth, 6) as 3 | 4 | 5 | 6,
        prefix: leaf ? undefined : index + 1,
      }}
      lead={leaf ? <span aria-hidden="true">{index + 1}</span> : undefined}
      count={capital(names(node.level))}
      badges={<CanonBadge status={node.canonStatus} testId={`project-node-canon-${node.id}`} />}
      actions={
        <>
          {(readOnly ? [] : levels).map((level) => (
            <NewButton
              key={level}
              tone="secondary"
              disabled={busy}
              data-testid={`project-node-add-${level}-${node.id}`}
              onClick={() => add(level, node.id)}
            >
              {t('projects.structure.add', { level: names(level) })}
            </NewButton>
          ))}
          <TypeRowActions
            name={name}
            sibling={
              readOnly
                ? undefined
                : {
                    index,
                    count,
                    busy,
                    to: (next) =>
                      run(() => moveNode(projectId, node.id, { place: next, parentId, beatId })),
                  }
            }
            moveTestIds={{ up: `project-node-up-${node.id}`, down: `project-node-down-${node.id}` }}
            onEdit={readOnly ? undefined : () => setEditing(node.id)}
            editTestId={`project-node-open-${node.id}`}
            fold={
              leaf
                ? undefined
                : {
                    open: open,
                    count: 0,
                    onToggle: () => setOpen(!open),
                    testId: `project-node-${node.id}-toggle`,
                    controls: bodyId,
                    label: name,
                  }
            }
            words={{
              edit: t('projects.structure.edit'),
              more: t('projects.common.more', { name }),
              first: t('projects.common.alreadyFirst'),
              last: t('projects.common.alreadyLast'),
            }}
            menuItems={readOnly ? undefined : moves}
            onDelete={readOnly ? undefined : () => void remove(tree, node)}
            deleteLabel={t('projects.structure.delete')}
            deleteDisabled={busy}
            deleteTestId={`project-node-delete-${node.id}`}
            menuTestId={`project-node-actions-${node.id}`}
          />
        </>
      }
    >
      {leaf ? (
        node.summary ? (
          <p className="types__description prose">{node.summary}</p>
        ) : null
      ) : (
        <div id={bodyId} hidden={!open} data-fold={bodyId}>
          {node.summary ? <p className="types__description prose">{node.summary}</p> : null}
          <OutlineBranch {...props} parentId={node.id} depth={depth + 1} />
        </div>
      )}
    </TypeRow>
  )
}
