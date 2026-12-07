import { ImageOff } from 'lucide-react'
import { ActionIcon } from './ActionIcon'
import { FieldImageInput } from './FieldImageInput'
import { PictureWithFallback } from './PictureWithFallback'
import type { FieldImageRef } from '../lore/types'
import { nodeImageApi } from '../projectEntities/nodeImages'
import { t } from '../i18n'
import { useUniverseAccess } from '../universes/access'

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
