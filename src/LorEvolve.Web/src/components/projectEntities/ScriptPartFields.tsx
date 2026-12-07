import { useOutletContext } from 'react-router-dom'
import { ImageOff } from 'lucide-react'
import { ActionIcon } from '../ActionIcon'
import { FieldImageInput } from '../FieldImageInput'
import { PictureWithFallback } from '../PictureWithFallback'
import { PanelLore } from './PanelLore'
import { ManuscriptWriter } from '../ManuscriptWriter'
import { MentionProse } from '../MentionProse'
import { Field } from '../Field'
import { t } from '../../i18n'
import type { WorkspaceContext } from '../../pages/UniverseWorkspace'
import type { FieldImageRef } from '../../lore/types'
import { nodeImageApi } from '../../projectEntities/nodeImages'
import {
  PANEL_SCRIPT,
  type PanelScript,
  type ProjectNodeDetail,
} from '../../projectEntities/structure'
import type { NodeDraft } from '../../projectEntities/useNodeEdit'
import { useUniverseAccess } from '../../universes/access'
import { QuietNote } from '../QuietNote'

const SCRIPT_ROWS: Record<(typeof PANEL_SCRIPT)[number], number> = {
  dialogue: 4,
  caption: 2,
  sfx: 2,
  notes: 3,
}

/** One textarea of a panel's script, labelled and with its placeholder. */
export function ScriptField({
  part,
  value,
  onChange,
  testId,
  readOnly = false,
}: {
  part: (typeof PANEL_SCRIPT)[number]
  value: string
  onChange: (value: string) => void
  testId: string
  readOnly?: boolean
}) {
  return (
    <Field
      as="textarea"
      label={t(`projects.structure.panel.${part}`)}
      rows={SCRIPT_ROWS[part]}
      maxLength={4000}
      readOnly={readOnly}
      value={value}
      onChange={(event) => onChange(event.target.value)}
      data-testid={testId}
    />
  )
}

export function ScriptPartFields({
  universeId,
  canEdit,
  draft,
  setDraft,
  name,
  isTooLong,
  setAnnouncement,
  isPanel,
  script,
  setScript,
}: {
  universeId: string
  canEdit: boolean
  draft: string
  setDraft: (draft: string) => void
  name: string
  isTooLong: boolean
  setAnnouncement: (text: string) => void
  isPanel: boolean
  script: PanelScript
  setScript: (script: PanelScript) => void
}) {
  return (
    <>
      {canEdit ? (
        <ManuscriptWriter
          universeId={universeId}
          value={draft}
          onChange={setDraft}
          readOnly={false}
          label={t('projects.script.writeLabel', { name })}
          placeholder={t('projects.script.placeholder')}
          invalid={isTooLong}
          onAnnounce={setAnnouncement}
          onReady={() => undefined}
        />
      ) : (
        <div
          className="manuscript__text manuscript__read prose"
          role="region"
          aria-label={t('projects.script.readLabel', { name })}
          tabIndex={0}
          data-testid="project-script-read"
        >
          {draft === '' ? (
            <QuietNote size="body">{t('projects.script.nothingYet')}</QuietNote>
          ) : (
            <MentionProse universeId={universeId} text={draft} />
          )}
        </div>
      )}

      {isPanel
        ? PANEL_SCRIPT.map((part) => (
            <ScriptField
              key={part}
              part={part}
              value={script[part]}
              onChange={(value) => setScript({ ...script, [part]: value })}
              testId={`project-script-panel-${part}`}
              readOnly={!canEdit}
            />
          ))
        : null}
    </>
  )
}

/**
 * A page's or panel's picture (#295), on the image field control: free crop, replace, recrop, remove. With no picture,
 * or one that fails to load, a placeholder holds its place; the script never depends on it.
 */
export function ComicArt({
  projectId,
  nodeId,
  label,
  image,
  onChanged,
}: {
  projectId: string
  nodeId: string
  label: string
  image: FieldImageRef | null
  onChanged: (image: FieldImageRef | null) => void
}) {
  const canEdit = useUniverseAccess().editContent
  const placeholder = (
    <span
      className="imagefield__preview imagefield__preview--blank"
      data-testid={`comic-art-placeholder-${nodeId}`}
    >
      <ActionIcon icon={ImageOff} />
      {t('projects.structure.art.missing')}
    </span>
  )
  // A reader who cannot edit sees the picture alone: upload, recrop and remove would only answer 403.
  if (!canEdit)
    return (
      <figure className="imagefield__row" data-testid={`comic-art-readonly-${nodeId}`}>
        {image ? (
          <PictureWithFallback
            className="imagefield__preview imagefield__preview--field"
            src={nodeImageApi(projectId, nodeId).url(image, 'crop')}
            alt={label}
            width={image.width}
            height={image.height}
            fallback={placeholder}
          />
        ) : (
          placeholder
        )}
      </figure>
    )
  return (
    <FieldImageInput
      universeId=""
      entityId={nodeId}
      fieldId={nodeId}
      name={label}
      shape={null}
      image={image}
      pending={null}
      onPending={() => undefined}
      onChanged={onChanged}
      disabled={false}
      api={nodeImageApi(projectId, nodeId)}
      placeholder={placeholder}
    />
  )
}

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
