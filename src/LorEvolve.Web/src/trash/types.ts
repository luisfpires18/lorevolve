import { t } from '../i18n'
import type { CanonStatusValue } from '../lore/types'

/** Mirrors the backend enum. What a row in the Trash is. */
export const TrashKind = {
  Entry: 0,
  Story: 1,
  Chapter: 2,
  Scene: 3,
  PlotArc: 4,
  // 5 was a plot beat, retired with plot beats (ADR 0070).
  WorldRule: 6,
  Relationship: 7,
  TimelineEvent: 8,
} as const

export type TrashKindValue = (typeof TrashKind)[keyof typeof TrashKind]

/** How each kind is named on screen. Words, never a colour alone. */
export const TRASH_KIND_LABELS: Record<TrashKindValue, string> = {
  get [TrashKind.Entry]() {
    return t('data.trash.kind.entry')
  },
  get [TrashKind.Story]() {
    return t('data.trash.kind.story')
  },
  get [TrashKind.Chapter]() {
    return t('data.trash.kind.chapter')
  },
  get [TrashKind.Scene]() {
    return t('data.trash.kind.scene')
  },
  get [TrashKind.PlotArc]() {
    return t('data.trash.kind.arc')
  },
  get [TrashKind.WorldRule]() {
    return t('data.trash.kind.worldRule')
  },
  get [TrashKind.Relationship]() {
    return t('data.trash.kind.relationship')
  },
  get [TrashKind.TimelineEvent]() {
    return t('data.trash.kind.timelineEvent')
  },
}

/** A kind's stable key: what a data attribute is built from, never the translated word. */
export const TRASH_KIND_KEYS: Record<TrashKindValue, string> = {
  [TrashKind.Entry]: 'entry',
  [TrashKind.Story]: 'story',
  [TrashKind.Chapter]: 'chapter',
  [TrashKind.Scene]: 'scene',
  [TrashKind.PlotArc]: 'arc',
  [TrashKind.WorldRule]: 'worldRule',
  [TrashKind.Relationship]: 'relationship',
  [TrashKind.TimelineEvent]: 'timelineEvent',
}

/** Mirrors the backend enum. Why a row cannot be restored yet, if it cannot. */
export const TrashBlock = {
  None: 0,
  StoryInTrash: 1,
  // 2 was "its arc is in the Trash", which only a plot beat could be (ADR 0070).
  /** An entry a relationship connects is in the Trash: that entry comes back first. */
  EntryInTrash: 3,
  /** Its type was deleted while it waited here: restoring it asks for another type (#610). */
  TypeDeleted: 4,
} as const

export type TrashBlockValue = (typeof TrashBlock)[keyof typeof TrashBlock]

/**
 * Mirrors the backend enum. What restoring an entry or story would do on the public portal: Trash keeps its public
 * selection (ADR 0036), so a restore can publish it again at once.
 */
export const TrashPublication = {
  None: 0,
  /** Selected, but its universe is private (or a story has no public summary): restoring shows nothing to readers. */
  Hidden: 1,
  /** Selected in a public universe: restoring makes it readable again straight away. */
  Visible: 2,
} as const

export type TrashPublicationValue = (typeof TrashPublication)[keyof typeof TrashPublication]

/**
 * One row in the Trash. Deliberately thin: it answers what was thrown away, where it was and when, and everything it
 * held is readable again the moment it comes back.
 *
 * The entry members are set for an entry only (and `canonStatus` for a moment). `storyId` is set for everything from a
 * story - a story's own id for a story - and `storyTitle` for what sits inside one; `plotArcId` and `plotArcTitle` for a
 * beat. A relationship's `name` reads it whole, and `entryId` is the entry it starts from, where it is opened once back.
 */
export interface TrashItem {
  kind: TrashKindValue
  id: string
  name: string
  trashedAt: string
  entityTypeId: string | null
  entityTypeName: string | null
  entityTypeIcon: string | null
  entityTypeAccentColor: string | null
  canonStatus: CanonStatusValue | null
  storyId: string | null
  storyTitle: string | null
  plotArcId: string | null
  plotArcTitle: string | null
  blockedBy: TrashBlockValue
  publication: TrashPublicationValue
  entryId?: string | null
  /** Set for a project's entry: the project it belongs to, and its name. */
  projectId?: string | null
  projectName?: string | null
}

export interface TrashPage {
  items: TrashItem[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

/** What erasing a story answers: every scene that went with it, live or in the Trash on its own. */
export interface TrashErasedStory {
  id: string
  erasedSceneIds: string[]
}

/** What a bulk delete answers: how many selected rows went, and every entry and scene that went with them. */
export interface TrashBulkErased {
  deleted: number
  erasedEntryIds: string[]
  erasedSceneIds: string[]
}

/** Mirrors `TrashRecoverySourceField`: a field of the deleted type the entry holds a value or picture in. */
export interface TrashRecoverySourceField {
  id: string
  name: string
  kind: number
  value: string | null
  optionTexts: string[]
  linkTargetTypeId: string | null
  hasPicture: boolean
}

/** Mirrors `TrashRecoveryTargetField`: an active field of the picked type, own or inherited. */
export interface TrashRecoveryTargetField {
  id: string
  name: string
  kind: number
  isRequired: boolean
  options: string[]
  linkTargetTypeId: string | null
}

/** One source field and where it goes; `toFieldId: null` is the author's "do not keep". */
export interface TrashRecoveryFieldMapping {
  fromFieldId: string
  toFieldId: string | null
}

/** Mirrors `TrashTypeRecoveryPreview`: what the entry holds and where it may go. */
export interface TrashTypeRecoveryPreview {
  originalTypeName: string
  scope: { projectId: string | null; projectName: string | null }
  sourceFields: TrashRecoverySourceField[]
  eligibleTypes: { id: string; name: string; icon: string | null; accentColor: string | null }[]
  target: {
    entityTypeId: string
    fields: TrashRecoveryTargetField[]
    suggested: TrashRecoveryFieldMapping[]
    requiredUnmapped: string[]
    /** Pairs whose link the target field's type or group limit refuses, by the API's one rule. */
    refused: TrashRecoveryFieldMapping[]
  } | null
}

/** What a recovery restore answers: the entry's id, and the fields the author chose not to keep. */
export interface TrashRecoveryRestored {
  entry: { id: string }
  discardedValues: string[]
  discardedPictures: string[]
}
