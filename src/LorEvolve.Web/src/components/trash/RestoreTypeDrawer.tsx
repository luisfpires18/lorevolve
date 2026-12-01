import { t, tx } from '../../i18n'
import { Quoted } from '../NameList'
import { Button } from '../Button'
import { Callout } from '../Callout'
import { Field } from '../Field'
import { FormMessage } from '../FormMessage'
import { LoadError } from '../LoadError'
import { QuietNote } from '../QuietNote'
import { SegmentedField } from '../SegmentedField'
import { SimpleFormDrawer } from '../SimpleFormDrawer'
import { choicesFor, mappingState } from '../../trash/trashTypeMapping'
import type { useTypeRecovery } from '../../trash/useTypeRecovery'
import type { TrashRecoveryRestored } from '../../trash/types'

/** The select value for the author's explicit "do not keep"; never a field id. */
const DROP = 'drop'

/**
 * Restoring a trashed entry whose type was deleted (#610): says the type is gone, offers Move to existing type or
 * Create another type, then one choice per field the entry holds, with the fields the picked type has no place for
 * listed for as long as it is picked. A failed read keeps the type and mode controls and offers a retry. Restore waits until every field is decided and the
 * picked type's required fields are filled; pictures the author does not keep are named as deleted for good first.
 * Cancel leaves the entry in the Trash.
 */
export function RestoreTypeDrawer({
  recovery,
  onRestored,
  onCancel,
}: {
  recovery: ReturnType<typeof useTypeRecovery>
  onRestored: (restored: TrashRecoveryRestored) => void
  /** Closed without restoring: the entry stays in the Trash. */
  onCancel: () => void
}) {
  const { item, preview, mode, typeId, mapping } = recovery
  if (!item) return null
  const target = preview?.target ?? null
  const sources = preview?.sourceFields ?? []
  const state = target ? mappingState(sources, target.fields, mapping, target.refused) : null
  const typeName = preview?.originalTypeName ?? item.entityTypeName ?? ''

  return (
    <SimpleFormDrawer
      testId="type-recovery"
      titleId="type-recovery-title"
      eyebrow={t('data.trash.recovery.eyebrow')}
      title={tx('data.trash.recovery.title', { name: <Quoted text={item.name} /> })}
      submitLabel={t('data.trash.recovery.restore')}
      busyLabel={t('data.trash.row.restoring')}
      disabled={!state?.canRestore}
      submitTestId="type-recovery-restore"
      cancelTestId="type-recovery-cancel"
      canSave={Boolean(state?.canRestore)}
      failed={t('data.trash.recovery.restoreFailed')}
      onSave={async () => onRestored(await recovery.restore())}
      onClose={onCancel}
    >
      <Callout
        look="callout"
        tone="warning"
        role="status"
        testId="type-recovery-warning"
        title={tx('data.trash.recovery.deletedTitle', { type: <Quoted text={typeName} /> })}
      >
        <p>{t('data.trash.recovery.deletedText')}</p>
      </Callout>

      {recovery.readError ? (
        <LoadError
          message={recovery.readError}
          onRetry={recovery.retry}
          testId="type-recovery-read-error"
          retryTestId="type-recovery-retry"
        />
      ) : null}
      {recovery.createError ? (
        <FormMessage testId="type-recovery-create-error">{recovery.createError}</FormMessage>
      ) : null}

      {preview ? (
        <>
          <SegmentedField
            label={t('data.trash.recovery.how')}
            value={mode}
            onChange={recovery.switchMode}
            options={[
              { value: 'move', label: t('data.trash.recovery.move'), testId: 'type-recovery-move' },
              {
                value: 'create',
                label: t('data.trash.recovery.create'),
                testId: 'type-recovery-create',
              },
            ]}
          />

          {mode === 'move' ? (
            <Field
              as="select"
              label={t('data.trash.recovery.type')}
              value={typeId}
              data-testid="type-recovery-type"
              onChange={(event) => recovery.pickType(event.target.value)}
            >
              <option value="">{t('data.trash.recovery.chooseType')}</option>
              {preview.eligibleTypes.map((type) => (
                <option key={type.id} value={type.id}>
                  {type.name}
                </option>
              ))}
            </Field>
          ) : target ? (
            <QuietNote testId="type-recovery-created">
              {tx('data.trash.recovery.created', {
                name: (
                  <Quoted
                    text={preview.eligibleTypes.find((type) => type.id === typeId)?.name ?? ''}
                  />
                ),
              })}
            </QuietNote>
          ) : (
            <Field
              name="type-recovery-name"
              label={t('data.trash.recovery.newName')}
              hint={t('data.trash.recovery.newNameHint')}
              value={recovery.newName}
              data-testid="type-recovery-name"
              onChange={(event) => recovery.setNewName(event.target.value)}
              after={
                <Button
                  tone="secondary"
                  disabled={recovery.creating || recovery.newName.trim() === ''}
                  onClick={() => void recovery.createType()}
                  data-testid="type-recovery-create-type"
                >
                  {recovery.creating
                    ? t('data.trash.recovery.creating')
                    : t('data.trash.recovery.createType')}
                </Button>
              }
            />
          )}

          {target && state ? (
            <>
              {sources.length === 0 ? (
                <QuietNote>{t('data.trash.recovery.nothingToMap')}</QuietNote>
              ) : (
                <Field
                  group="fieldset"
                  label={t('data.trash.recovery.fields')}
                  hint={t('data.trash.recovery.fieldsHint')}
                >
                  {sources.map((source) => (
                    <Field
                      key={source.id}
                      as="select"
                      label={source.name}
                      hint={
                        source.hasPicture
                          ? t('data.trash.recovery.holdsPicture')
                          : source.value
                            ? t('data.trash.recovery.holds', { value: source.value })
                            : undefined
                      }
                      value={source.id in mapping ? (mapping[source.id] ?? DROP) : ''}
                      data-testid={`type-recovery-field-${source.name}`}
                      onChange={(event) =>
                        recovery.setMapping({
                          ...mapping,
                          [source.id]: event.target.value === DROP ? null : event.target.value,
                        })
                      }
                    >
                      <option value="" disabled>
                        {t('data.trash.recovery.chooseField')}
                      </option>
                      {choicesFor(source, target.fields, target.refused).map((field) => (
                        <option key={field.id} value={field.id}>
                          {field.name}
                        </option>
                      ))}
                      <option value={DROP}>{t('data.trash.recovery.drop')}</option>
                    </Field>
                  ))}
                </Field>
              )}

              {state.incompatible.length > 0 ? (
                <Callout
                  look="callout"
                  tone="warning"
                  role="status"
                  testId="type-recovery-incompatible"
                >
                  <p>
                    {t('data.trash.recovery.incompatible', {
                      fields: state.incompatible.map((field) => field.name).join(', '),
                    })}
                  </p>
                </Callout>
              ) : null}
              {state.doubled ? (
                <FormMessage testId="type-recovery-doubled">
                  {t('data.trash.recovery.doubled')}
                </FormMessage>
              ) : null}
              {state.requiredMissing.length > 0 ? (
                <Callout
                  look="callout"
                  tone="warning"
                  role="status"
                  testId="type-recovery-required"
                >
                  <p>
                    {t('data.trash.recovery.required', {
                      fields: state.requiredMissing.map((field) => field.name).join(', '),
                    })}
                  </p>
                </Callout>
              ) : null}
              {state.picturesLost.length > 0 ? (
                <Callout
                  look="callout"
                  tone="warning"
                  role="status"
                  testId="type-recovery-pictures"
                >
                  <p>
                    {t('data.trash.recovery.picturesLost', {
                      fields: state.picturesLost.map((field) => field.name).join(', '),
                    })}
                  </p>
                </Callout>
              ) : null}
            </>
          ) : null}
        </>
      ) : recovery.readError ? null : (
        <QuietNote>{t('data.trash.recovery.loading')}</QuietNote>
      )}
    </SimpleFormDrawer>
  )
}
