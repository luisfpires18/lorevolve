import type { ManuscriptPartGroup } from '../components/ManuscriptParts'
import { t } from '../i18n'
import { nameOf } from './levelWords'
import { scriptGroups } from './scriptGroups'
import type { ProjectStructureTree } from './structure'

/** The Script page's list of parts, each untitled one named with the author's word for its level. */
export function scriptParts({
  tree,
  scriptPath,
  names,
}: {
  tree: ProjectStructureTree
  scriptPath: string
  names: (key: string) => string
}): ManuscriptPartGroup[] {
  return scriptGroups(tree, (node) => nameOf(node, names)).map(({ key, label, parts }) => ({
    key,
    label: label === undefined ? undefined : <bdi>{label}</bdi>,
    parts: parts.map(({ node, title }) => ({
      id: node.id,
      title,
      to: `${scriptPath}?node=${node.id}`,
      mark:
        node.bodyLength > 0 ? (
          <span className="visually-hidden">{`, ${t('projects.script.hasText')}`}</span>
        ) : null,
    })),
  }))
}
