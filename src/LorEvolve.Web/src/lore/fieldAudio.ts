import { apiFetch } from '../lib/api'
import type { FieldAudioRef } from './types'

function audioBase(universeId: string, entityId: string, fieldId: string) {
  return `/api/universes/${universeId}/entities/${entityId}/field-audio/${fieldId}`
}

/** Where an Audio field's track is streamed from: same-origin, authenticated, a new address on every upload. */
export function fieldAudioUrl(universeId: string, entityId: string, audio: FieldAudioRef) {
  return `${audioBase(universeId, entityId, audio.fieldId)}/${audio.assetId}`
}

/** Sets an Audio field's MP3 on an entry that exists, replacing what it had. */
export function setFieldAudio(universeId: string, entityId: string, fieldId: string, file: File) {
  const body = new FormData()
  body.append('file', file)
  return apiFetch<FieldAudioRef>(audioBase(universeId, entityId, fieldId), { method: 'PUT', body })
}

export function removeFieldAudio(universeId: string, entityId: string, fieldId: string) {
  return apiFetch<void>(audioBase(universeId, entityId, fieldId), { method: 'DELETE' })
}
