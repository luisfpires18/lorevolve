import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { EditorNotices } from './EditorNotices'
import { FormMessage } from './FormMessage'
import { QuietNote } from './QuietNote'
import { SaveBar } from './SaveAction'
import { Section } from './Section'
import { PanelFields } from './projectEntities/ScriptPartFields'
import type { ProjectNodeSummary } from '../projectEntities/structure'
import { draftOf, nodeChangedCode, useNodeEdit } from '../projectEntities/useNodeEdit'
import { useSaveShortcut } from '../lib/useSaveShortcut'
import { t } from '../i18n'
import { useUniverseAccess } from '../universes/access'

/**
 * A page's panels as cards (#295): each with its visual description, its script and its artwork, saved on its own over
 * the version it was read at. Adding, ordering and deleting panels stays in the outline.
 */
export function ComicPageEditor({
  projectId,
  panels,
  onDirtyChange,
  onSavingChange,
}: {
  projectId: string
  panels: ProjectNodeSummary[]
  /** Any card unsaved, or saving: the drawer guards and locks for them. */
  onDirtyChange: (dirty: boolean) => void
  onSavingChange: (saving: boolean) => void
}) {
  const [states, setStates] = useState<Record<string, { dirty: boolean; saving: boolean }>>({})
  const report = useCallback((id: string, dirty: boolean, saving: boolean) => {
    setStates((current) => ({ ...current, [id]: { dirty, saving } }))
  }, [])
  const live = panels.map((panel) => states[panel.id])
  const [anyDirty, anySaving] = [live.some((one) => one?.dirty), live.some((one) => one?.saving)]
  useEffect(() => {
    onDirtyChange(anyDirty)
    onSavingChange(anySaving)
  }, [anyDirty, anySaving, onDirtyChange, onSavingChange])

  return (
    <Section
      level={3}
      title={t('projects.structure.panel.panels')}
      titleProps={{ tone: 'rule' }}
      testId="comic-page-editor"
    >
      {panels.length === 0 ? (
        <QuietNote spacing="flush">{t('projects.structure.panel.none')}</QuietNote>
      ) : (
        panels.map((panel, index) => (
          <PanelCard
            key={panel.id}
            projectId={projectId}
            panelId={panel.id}
            number={index + 1}
            report={report}
          />
        ))
      )}
    </Section>
  )
}

function PanelCard({
  projectId,
  panelId,
  number,
  report,
}: {
  projectId: string
  panelId: string
  number: number
  report: (id: string, dirty: boolean, saving: boolean) => void
}) {
  const edit = useNodeEdit(projectId, panelId, nodeChangedCode)
  const { node, draft, setDraft } = edit
  const saving = edit.isSaving
  const canEdit = useUniverseAccess().editContent
  const statusId = useId()
  const [saves, setSaves] = useState(0)
  const card = useRef<HTMLDivElement>(null)

  const testId = (part: string) => `comic-panel-${panelId}-${part}`
  const isDirty = !saving && edit.isDirty
  useEffect(() => {
    report(panelId, isDirty, saving)
  }, [report, panelId, isDirty, saving])

  function save() {
    if (!node || saving || !edit.isDirty || !canEdit) return
    const sent = draft
    const fields = { body: sent.body, script: sent.script, canonEntity: sent.canonEntity }
    void edit.save(fields, (saved) => {
      edit.setNode(saved)
      // The server trims, so show what it kept; anything typed while saving stays.
      setDraft((current) => (current === sent ? draftOf(saved) : current))
      setSaves((value) => value + 1)
    })
  }

  // Ctrl+S or Cmd+S saves the card the focus is in.
  useSaveShortcut(save, { scope: card })

  return (
    <Section
      level={4}
      title={node?.title ?? `${t('projects.structure.levels.panel')} ${number}`}
      testId={`comic-panel-${panelId}`}
    >
      {node ? (
        <div ref={card} className="comicpanel">
          <PanelFields
            projectId={projectId}
            node={node}
            draft={draft}
            setDraft={setDraft}
            saving={saving}
            onImageChanged={(image) => edit.setNode({ ...node, image })}
            testId={testId}
            rows={3}
            artFirst
          />
          <EditorNotices
            testId={`comic-panel-${panelId}`}
            conflict={
              edit.changed
                ? {
                    text: t('projects.structure.changed'),
                    onLoadSaved: edit.reload,
                    loadLabel: t('projects.script.reload'),
                  }
                : null
            }
            failure={edit.message}
            failureTestId={testId('failed')}
          />
          {canEdit ? (
            <SaveBar
              keyShortcuts
              save={{
                label: t('shell.actions.save'),
                isDirty: edit.isDirty,
                isSaving: saving,
                saves,
                restingStatus: t('projects.structure.panel.saved'),
                statusId,
                statusTestId: testId('status'),
                testId: testId('save'),
                type: 'button',
                onSave: save,
              }}
            />
          ) : null}
        </div>
      ) : edit.message ? (
        <FormMessage>{edit.message}</FormMessage>
      ) : null}
    </Section>
  )
}
