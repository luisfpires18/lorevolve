import { useOutletContext } from 'react-router-dom'
import { ComicArt } from '../ComicArt'
import { Field } from '../Field'
import { ScriptField } from './ScriptPartFields'
import { PanelLore } from './PanelLore'
import type { WorkspaceContext } from '../../pages/UniverseWorkspace'
import type { FieldImageRef } from '../../lore/types'
import { PANEL_SCRIPT, type ProjectNodeDetail } from '../../projectEntities/structure'
import type { NodeDraft } from '../../projectEntities/useNodeEdit'
import { t } from '../../i18n'
import { useUniverseAccess } from '../../universes/access'

/**
 * A panel's fields: visual description, script, lore link and artwork, for the node drawer and a page's panel cards.
 * A new panel field goes here. Catalogue: `docs/design/ui-components.md`.
 */
export function PanelFields({
  projectId,
  node,
  draft,
  setDraft,
  saving,
  onImageChanged,
  testId,
  rows,
  artFirst = false,
}: {
  projectId: string
  node: ProjectNodeDetail
  draft: NodeDraft
  setDraft: (draft: NodeDraft) => void
  saving: boolean
  onImageChanged: (image: FieldImageRef | null) => void
  /** The test id of the visual description or one script field. */
  testId: (part: 'visual' | (typeof PANEL_SCRIPT)[number]) => string
  /** The visual description's height. */
  rows: number
  /** A card opens with the artwork; the drawer ends with it. */
  artFirst?: boolean
}) {
  const canEdit = useUniverseAccess().editContent
  const universeId = useOutletContext<WorkspaceContext | undefined>()?.universe.id
  const art = (
    <ComicArt
      projectId={projectId}
      nodeId={node.id}
      label={t('projects.structure.art.panelArt')}
      image={node.image}
      onChanged={onImageChanged}
    />
  )

  return (
    <>
      {artFirst ? art : null}
      <Field
        as="textarea"
        label={t('projects.structure.panel.visualDescription')}
        rows={rows}
        readOnly={!canEdit}
        value={draft.body}
        onChange={(event) => setDraft({ ...draft, body: event.target.value })}
        data-testid={testId('visual')}
      />
      {PANEL_SCRIPT.map((part) => (
        <ScriptField
          key={part}
          part={part}
          value={draft.script[part]}
          onChange={(value) => setDraft({ ...draft, script: { ...draft.script, [part]: value } })}
          testId={testId(part)}
          readOnly={!canEdit}
        />
      ))}
      {universeId ? (
        <PanelLore
          universeId={universeId}
          panelId={node.id}
          chosen={draft.canonEntity}
          busy={saving || !canEdit}
          showChosen
          onChange={(canonEntity) => setDraft({ ...draft, canonEntity })}
        />
      ) : null}
      {artFirst ? null : art}
    </>
  )
}
