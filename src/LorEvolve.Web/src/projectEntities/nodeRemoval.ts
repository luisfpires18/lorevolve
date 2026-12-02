import { confirmAction } from '../lib/confirm'
import { t, tn } from '../i18n'
import { nameOf } from './levelWords'
import { descendantCount, type ProjectNodeSummary, type ProjectStructureTree } from './structure'

/** Asks before a node and everything inside it goes; true when the author agrees. Shared by every outline. */
export async function confirmRemoveNode(
  tree: ProjectStructureTree,
  node: ProjectNodeSummary,
  names: (key: string) => string,
) {
  const inside = descendantCount(tree, node.id)
  return confirmAction({
    title: t('projects.structure.deleteTitle', { name: nameOf(node, names) }),
    message:
      inside === 0
        ? t('projects.structure.deleteEmpty')
        : tn('projects.structure.deleteMessage', inside),
    confirmLabel: t('projects.structure.delete'),
    variant: 'destructive',
  })
}
