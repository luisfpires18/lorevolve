import { apiFetch } from '../lib/api'
import type { LevelInput, ProjectLevel } from './levelRows'

/** A project's structure levels (#615): the ordered list, saved whole over the version it was read at. */
export interface ProjectLevelsResponse {
  projectId: string
  levels: ProjectLevel[]
  version: string
  /** No levels saved: the format's own list. */
  isDefault: boolean
  isEditable: boolean
}

/** 409: a save would leave content in a level the new list drops or no longer allows; the body counts it per level. */
export const PROJECT_STRUCTURE_CONFLICT = 'project_structure_conflict'
/** 409: the levels were saved by someone else after they were read; the body carries `currentVersion`. */
export const PROJECT_LEVELS_CHANGED = 'project_levels_changed'

const base = (projectId: string) => `/api/projects/${projectId}/levels`

export function getProjectLevels(projectId: string, signal?: AbortSignal) {
  return apiFetch<ProjectLevelsResponse>(base(projectId), { signal })
}

export function saveProjectLevels(
  projectId: string,
  levels: LevelInput[],
  expectedVersion: string,
) {
  return apiFetch<ProjectLevelsResponse>(base(projectId), {
    method: 'PUT',
    body: JSON.stringify({ levels, expectedVersion }),
  })
}

/** Drops the saved levels for the format's own, when every node fits them. */
export function restoreProjectLevels(projectId: string, expectedVersion: string) {
  return apiFetch<ProjectLevelsResponse>(
    `${base(projectId)}?expectedVersion=${encodeURIComponent(expectedVersion)}`,
    { method: 'DELETE' },
  )
}
