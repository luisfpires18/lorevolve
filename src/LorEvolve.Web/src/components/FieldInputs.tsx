import { useState } from 'react'
import { useI18n } from '../i18n'
import { namesEras } from '../chronology/format'
import type { Chronology } from '../chronology/types'
import type { FieldImageRef, FieldValueInput } from '../lore/types'
import { FieldKind, isYearMeaning } from '../lore/fieldKinds'
import type { FieldDefinition } from '../lore/typeDefinitions'
import { Field } from './Field'
import { FieldImageInput, type PendingFieldImage } from './FieldImageInput'
import { FieldAudioInput, type FieldAudioBinding } from './FieldAudioInput'
import { EntityPicker, type EntityChoice, type QuickCreateOptions } from './EntityPicker'

/** What an Image field needs beyond a value: the entry it belongs to, and its picture, stored or held until the entry exists. */
export interface FieldImageBinding {
  /** Null while the entry is new: the picture is held, and the page uploads it after the create call. */
  entityId: string | null
  stored: FieldImageRef | null
  pending: PendingFieldImage | null
  onPending: (pending: PendingFieldImage | null) => void
  onChanged: (image: FieldImageRef | null) => void
  disabled?: boolean
  disabledHint?: string
}

interface FieldInputProps {
  definition: FieldDefinition
  value: FieldValueInput

  /** The universe a link field searches. */
  universeId: string

  /** Never offered to a link field: the entry being edited. */
  excludeId?: string

  /**
   * The entry this field held when the form opened, with its name - "(in Trash)" when it is there, since the listing never
   * offers one. Shown as the choice until it is changed, so a save that touches another field keeps the link as it was.
   */
  heldReference?: EntityChoice | null

  /** How the universe keeps time, for a number that is a year in one of its date periods (eras). */
  chronology: Chronology
  onChange: (next: FieldValueInput) => void

  /** A link field offers Quick Create with this (Issue #25): the entry form, for someone who may create Lore. */
  quickCreate?: QuickCreateOptions | null

  /** Where an Image field keeps its picture. An Image field is not offered without it. */
  image?: FieldImageBinding

  /** Where an Audio field keeps its track. An Audio field is not offered without it. */
  audio?: FieldAudioBinding

  /** What the API refused about this field, drawn under its control and named by it. */
  error?: string
}

/** What `Field` hands a labelable control. */
type Control = { id: string; 'aria-describedby'?: string; 'aria-invalid'?: true }

/** Renders the one control the field's kind calls for. */
export function FieldInput({
  definition,
  value,
  universeId,
  excludeId,
  heldReference,
  chronology,
  onChange,
  quickCreate = null,
  image,
  audio,
  error,
}: FieldInputProps) {
  const { t } = useI18n()
  const id = `field-${definition.id}`
  const label = definition.name
  const requiredMark = definition.isRequired

  // A link chosen in this form, kept for its name: the value itself is only an id.
  const [chosen, setChosen] = useState<EntityChoice | null>(null)

  // A birth or death year on a universe with date periods is written in one of them, and so is any
  // number that already carries one - showing it keeps a save from quietly dropping it.
  const yearMeaning = isYearMeaning(definition.semantic)
  const showsEra = namesEras(chronology) && (yearMeaning || value.eraId !== null)

  function patch(part: Partial<FieldValueInput>) {
    onChange({ ...value, ...part })
  }

  const numberInput = (control: Control) => (
    <input
      {...control}
      type="number"
      className="field__input"
      min={showsEra && value.eraId ? 1 : undefined}
      step={showsEra && value.eraId ? 1 : undefined}
      value={value.number ?? ''}
      onChange={(event) =>
        patch({ number: event.target.value === '' ? null : Number(event.target.value) })
      }
    />
  )

  // A picture is not a value: it is its own write, and the field's definition only says how it is cropped.
  if (definition.kind === FieldKind.Image) {
    return image ? (
      <FieldImageInput
        universeId={universeId}
        entityId={image.entityId}
        fieldId={definition.id}
        name={definition.name}
        shape={definition.imageShape}
        image={image.stored}
        pending={image.pending}
        onPending={image.onPending}
        onChanged={image.onChanged}
        disabled={image.disabled ?? false}
        disabledHint={image.disabledHint}
      />
    ) : null
  }

  // A track, like a picture, is its own write.
  if (definition.kind === FieldKind.Audio) {
    return audio ? (
      <FieldAudioInput
        universeId={universeId}
        fieldId={definition.id}
        name={definition.name}
        {...audio}
      />
    ) : null
  }

  // A link is searched for rather than listed, and only among the entries the field allows: exactly its allowed type, or
  // any type when it has none. The API decides what is offered and checks what is saved.
  if (definition.kind === FieldKind.EntityReference) {
    const held = value.referencedEntityId
      ? chosen?.id === value.referencedEntityId
        ? chosen
        : heldReference?.id === value.referencedEntityId
          ? heldReference
          : { id: value.referencedEntityId, name: t('entityTypes.input.unavailable') }
      : null

    return (
      <EntityPicker
        label={label}
        requiredMark={requiredMark}
        universeId={universeId}
        value={held}
        onChange={(next) => {
          setChosen(next)
          patch({ referencedEntityId: next?.id ?? null })
        }}
        excludeId={excludeId}
        entityTypeId={definition.targetEntityTypeId}
        entityTypeGroupId={definition.targetGroupId}
        quickCreate={quickCreate}
        error={error}
      />
    )
  }

  if (definition.kind === FieldKind.MultiSelect) {
    return (
      <Field label={label} requiredMark={requiredMark} id={id} group error={error}>
        {(control) => (
          <div className="choices" {...control}>
            {definition.options.map((option) => {
              const chosen = value.optionIds?.includes(option.id) ?? false
              return (
                <label className="check" key={option.id}>
                  <input
                    type="checkbox"
                    checked={chosen}
                    onChange={(event) => {
                      const current = value.optionIds ?? []
                      patch({
                        optionIds: event.target.checked
                          ? [...current, option.id]
                          : current.filter((candidate) => candidate !== option.id),
                      })
                    }}
                  />
                  <span>{option.value}</span>
                </label>
              )
            })}
          </div>
        )}
      </Field>
    )
  }

  return (
    <Field label={label} requiredMark={requiredMark} id={id} error={error}>
      {(control) => (
        <>
          {definition.kind === FieldKind.ShortText ? (
            <input
              {...control}
              className="field__input"
              value={value.text ?? ''}
              onChange={(event) => patch({ text: event.target.value })}
            />
          ) : null}

          {definition.kind === FieldKind.LongText ? (
            <textarea
              {...control}
              className="field__input field__input--area"
              rows={3}
              value={value.text ?? ''}
              onChange={(event) => patch({ text: event.target.value })}
            />
          ) : null}

          {definition.kind === FieldKind.Number ? (
            showsEra ? (
              <div className="fieldera">
                <select
                  className="field__input field__input--select"
                  aria-label={t('entityTypes.input.datePeriodLabel', { name: definition.name })}
                  value={value.eraId ?? ''}
                  onChange={(event) => patch({ eraId: event.target.value || null })}
                  data-testid={`field-era-${definition.id}`}
                >
                  <option value="">
                    {yearMeaning
                      ? t('entityTypes.input.chooseDatePeriod')
                      : t('entityTypes.input.noDatePeriod')}
                  </option>
                  {chronology.eras.map((era) => (
                    <option key={era.id} value={era.id}>
                      {era.abbreviation ? `${era.name} (${era.abbreviation})` : era.name}
                    </option>
                  ))}
                </select>
                {numberInput(control)}
              </div>
            ) : (
              numberInput(control)
            )
          ) : null}

          {definition.kind === FieldKind.Boolean ? (
            <label className="check">
              <input
                {...control}
                type="checkbox"
                checked={value.boolean ?? false}
                onChange={(event) => patch({ boolean: event.target.checked })}
              />
              <span>{t('entityTypes.input.yes')}</span>
            </label>
          ) : null}

          {definition.kind === FieldKind.Date ? (
            <input
              {...control}
              type="date"
              className="field__input"
              value={value.date ? value.date.slice(0, 10) : ''}
              onChange={(event) =>
                patch({ date: event.target.value ? `${event.target.value}T00:00:00Z` : null })
              }
            />
          ) : null}

          {definition.kind === FieldKind.Select ? (
            <select
              {...control}
              className="field__input field__input--select"
              value={value.optionIds?.[0] ?? ''}
              onChange={(event) =>
                patch({ optionIds: event.target.value ? [event.target.value] : [] })
              }
            >
              <option value="">{t('entityTypes.input.notSet')}</option>
              {definition.options.map((option) => (
                <option key={option.id} value={option.id}>
                  {option.value}
                </option>
              ))}
            </select>
          ) : null}
        </>
      )}
    </Field>
  )
}
