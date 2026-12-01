import { useCallback } from 'react'
import { useI18n } from '../../i18n'
import { useAsyncRead } from '../../lib/useAsyncRead'
import {
  isWritingBuiltIn,
  levelName,
  LEVEL_NAME_MAX,
  rowsOf,
  writingRemovable,
  type LevelRow,
} from '../../projectEntities/levelRows'
import { getProjectLevels, type ProjectLevelsResponse } from '../../projectEntities/levels'
import { useLevelsEditor, levelWordOf } from '../../projectEntities/useLevelsEditor'
import { Button } from '../Button'
import { CheckField } from '../CheckField'
import { EmptyState } from '../EmptyState'
import { Field } from '../Field'
import { FormMessage } from '../FormMessage'
import { PageHeader } from '../PageHeader'
import { ReadGate } from '../ReadGate'
import { SaveBar } from '../SaveAction'
import { Section } from '../Section'
import { StaleChoice } from '../StaleChoice'
import { LevelsConflict } from './LevelsConflict'
import { LevelsPreview } from './LevelsPreview'
import { SectionListEditor } from '../lore/SectionListEditor'

/**
 * A project's structure levels (#646): read here, drawn as the editor for authors who may edit content, as a plain list
 * for everyone else. A project whose format has no node structure answers 404, which says to choose a format first.
 * `structureHref` is the Structure view a refused save points to. `writing` locks a story's built-in levels (#647).
 */
export function ProjectLevels({
  projectId,
  canEdit,
  structureHref,
  writing = false,
}: {
  projectId: string
  canEdit: boolean
  structureHref: string
  writing?: boolean
}) {
  const { t } = useI18n()
  const read = useCallback(
    (signal: AbortSignal) => getProjectLevels(projectId, signal),
    [projectId],
  )
  const { load, retry } = useAsyncRead(read, {
    missing: true,
    key: projectId,
    failed: t('projects.levels.failed'),
  })

  return (
    <ReadGate
      load={load}
      loading={{ text: t('projects.levels.loading'), testId: 'project-levels-loading' }}
      error={{ onRetry: retry, testId: 'project-levels-failed' }}
      missing={
        <EmptyState
          title={t('projects.levels.missing')}
          hint={t('projects.levels.missingHint')}
          testId="project-levels-missing"
        />
      }
    >
      {(levels) =>
        canEdit ? (
          <LevelsEditor
            projectId={projectId}
            initial={levels}
            structureHref={structureHref}
            writing={writing}
          />
        ) : (
          <Section testId="project-levels-page">
            <PageHeader
              level={2}
              size="panel"
              title={t('projects.levels.title')}
              lede={t('projects.levels.lede')}
            />
            <ol className="plainlist" data-testid="project-levels-list">
              {rowsOf(levels.levels, levelWordOf).map((row) => (
                <li key={row.key}>{row.label}</li>
              ))}
            </ol>
          </Section>
        )
      }
    </ReadGate>
  )
}

/** The levels as a draft: name, can be skipped, order, add and remove, and what a save would change. */
function LevelsEditor({
  projectId,
  initial,
  structureHref,
  writing,
}: {
  projectId: string
  initial: ProjectLevelsResponse
  structureHref: string
  writing: boolean
}) {
  const { t } = useI18n()
  const editor = useLevelsEditor(projectId, initial)
  const { rows, saver, changes } = editor
  const nameOf = (row: LevelRow, index: number) =>
    row.label.trim() || t('projects.levels.rowName', { n: index + 1 })
  const nameOfKey = (key: string) => {
    const level = editor.saved.levels.find((item) => item.key === key)
    return level ? levelName(level, levelWordOf) : levelWordOf(key)
  }

  return (
    <Section testId="project-levels-page">
      <PageHeader
        level={2}
        size="panel"
        title={t('projects.levels.title')}
        lede={t('projects.levels.lede')}
        actions={
          editor.saved.isDefault ? null : (
            <Button
              tone="secondary"
              disabled={saver.isSaving}
              onClick={() => void editor.restore()}
              data-testid="levels-restore"
            >
              {t('projects.levels.restore')}
            </Button>
          )
        }
      />

      {editor.staleVersion ? (
        <StaleChoice
          testId="levels"
          boxId="levels-stale"
          loadId="levels-load-saved"
          title={t('projects.levels.staleTitle')}
          text={t('projects.levels.staleText')}
          busy={saver.isSaving}
          keepLabel={t('projects.levels.keepMine')}
          onKeepMine={editor.keepMine}
          loadLabel={t('projects.levels.loadSaved')}
          onLoadSaved={() => void editor.loadSaved()}
        />
      ) : null}
      {editor.conflict ? (
        <LevelsConflict
          levels={editor.conflict}
          nameOfKey={nameOfKey}
          structureHref={structureHref}
        />
      ) : null}
      <FormMessage testId="levels-error">{saver.message}</FormMessage>

      <SectionListEditor
        bare
        sections={rows}
        sectionLabel={nameOf}
        move={editor.move}
        add={editor.add}
        remove={editor.remove}
        canRemove={(row) => rows.length > 1 && (!writing || writingRemovable(row))}
        words={{
          add: t('projects.levels.add'),
          remove: t('projects.levels.remove'),
          removeLabel: (row, index) =>
            t('projects.levels.removeLabel', { name: nameOf(row, index) }),
        }}
        testIds={{
          row: (index) => `level-row-${index}`,
          up: (index) => `level-up-${index}`,
          down: (index) => `level-down-${index}`,
          remove: (index) => `level-remove-${index}`,
          add: 'level-add',
        }}
        row={(row, index) => (
          <>
            <Field
              label={t('projects.levels.name')}
              name={null}
              dir="auto"
              maxLength={LEVEL_NAME_MAX}
              value={row.label}
              onChange={(event) => editor.update(row.key, { label: event.target.value })}
              error={saver.fieldErrors[`levels[${index}].label`]}
              data-testid={`level-name-${index}`}
            />
            <CheckField
              className="field--flow"
              label={<span>{t('projects.levels.skippable')}</span>}
              checked={row.isOptional}
              disabled={writing && isWritingBuiltIn(row)}
              onChange={(checked) => editor.update(row.key, { isOptional: checked })}
              testId={`level-skippable-${index}`}
            />
          </>
        )}
      />

      <LevelsPreview changes={changes} rows={rows} />

      <SaveBar
        keyShortcuts
        save={{
          label: t('projects.levels.save'),
          isDirty: editor.isDirty,
          isSaving: saver.isSaving,
          saves: editor.saves,
          restingStatus: t('projects.levels.resting'),
          statusId: 'levels-status',
          statusTestId: 'levels-status',
          testId: 'levels-save',
          type: 'button',
          onSave: () => void editor.submit(),
        }}
      >
        <Button
          tone="secondary"
          disabled={!editor.isDirty || saver.isSaving}
          onClick={editor.discard}
          data-testid="levels-discard"
        >
          {t('projects.levels.discard')}
        </Button>
      </SaveBar>
    </Section>
  )
}
