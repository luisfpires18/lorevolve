import { useState } from 'react'
import { useI18n } from '../i18n'
import { ApiError } from '../lib/api'
import { confirmAction } from '../lib/confirm'
import { fieldAudioUrl, removeFieldAudio, setFieldAudio } from '../lore/fieldAudio'
import type { FieldAudioRef } from '../lore/types'
import { Field } from './Field'
import { PictureActions } from './PictureActions'

/** What an Audio field needs: the entry it belongs to (null while new) and its stored track. */
export interface FieldAudioBinding {
  entityId: string | null
  stored: FieldAudioRef | null
  onChanged: (audio: FieldAudioRef | null) => void
  disabled?: boolean
  disabledHint?: string
}

/** Mirrors `EntityFieldAudioEndpoints.MaxUploadBytes`; the API checks again. */
const MAX_BYTES = 20 * 1024 * 1024

/**
 * An Audio field's control: play the stored MP3, upload or replace it, remove it. A track is its own write, on an entry
 * that exists: a new entry is saved first. Reuses the picture control's actions without Reframe.
 */
export function FieldAudioInput({
  universeId,
  entityId,
  fieldId,
  name,
  stored: audio,
  onChanged,
  disabled = false,
  disabledHint,
}: FieldAudioBinding & { universeId: string; fieldId: string; name: string }) {
  const { t } = useI18n()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const inputId = `field-audio-${fieldId}`
  const testId = (part: string) => `field-audio-${fieldId}-${part}`

  // Not a list read: one write at a time, its refusal shown under the field.
  async function write(work: () => Promise<void>, failed: string) {
    setBusy(true)
    setError(null)
    try {
      await work()
    } catch (caught) {
      setError(caught instanceof ApiError && caught.message ? caught.message : failed)
    } finally {
      setBusy(false)
    }
  }

  function choose(file: File | undefined) {
    if (!file || !entityId) return
    if (file.size > MAX_BYTES) {
      setError(t('entity.fieldAudio.tooLarge'))
      return
    }
    void write(
      async () => onChanged(await setFieldAudio(universeId, entityId, fieldId, file)),
      t('entity.fieldAudio.uploadFailed', { name }),
    )
  }

  async function remove() {
    if (!entityId) return
    const confirmed = await confirmAction({
      title: t('entity.fieldAudio.confirm.title'),
      message: t('entity.fieldAudio.confirm.message'),
      confirmLabel: t('entity.fieldAudio.confirm.confirm'),
      variant: 'destructive',
    })
    if (!confirmed) return
    void write(async () => {
      await removeFieldAudio(universeId, entityId, fieldId)
      onChanged(null)
    }, t('entity.fieldAudio.removeFailed'))
  }

  return (
    <Field
      label={name}
      id={inputId}
      className="stack stack--2"
      data-testid={`field-audio-${fieldId}`}
      hint={
        <>
          {disabledHint ? <span>{disabledHint}</span> : null}{' '}
          <span>{entityId ? t('entity.fieldAudio.rules') : t('entity.fieldAudio.saveFirst')}</span>
        </>
      }
      error={error ?? undefined}
      announce
      errorTestId={testId('error')}
    >
      {(control) => (
        <div className="imagefield__row">
          {audio && entityId ? (
            <audio
              controls
              preload="none"
              src={fieldAudioUrl(universeId, entityId, audio)}
              aria-label={name}
              data-testid={testId('player')}
            />
          ) : null}
          <div className="imagefield__actions">
            <PictureActions
              control={control}
              inputId={inputId}
              accept="audio/mpeg,.mp3"
              hasPicture={Boolean(audio)}
              busy={busy}
              disabled={disabled || !entityId}
              onFile={choose}
              onRemove={() => void remove()}
              labels={{
                add: t('entity.fieldAudio.add'),
                replace: t('entity.fieldAudio.replace'),
                remove: t('entity.fieldAudio.remove'),
                removing: t('entity.image.removing'),
              }}
              testIds={{ input: testId('input'), remove: testId('remove') }}
            />
          </div>
        </div>
      )}
    </Field>
  )
}
