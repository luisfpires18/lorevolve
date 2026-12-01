import { apiFetch } from '../lib/api'
import type { EntryIds } from '../lore/types'
import type {
  ProjectEntityDetail,
  ProjectEntityImport,
  ProjectEntityInput,
  ProjectEntityPage,
  ProjectEntityType,
  ProjectFieldInput,
  ProjectTemplate,
  ProjectTypeInput,
} from './types'

/** A project's own schema and entries (#144). Reached through the project, which resolves to its universe's access. */
const base = (projectId: string) => `/api/projects/${projectId}`

/** The 409 code of a project entry save over a newer version. */
export const PROJECT_ENTRY_CHANGED = 'project_entity_changed'

export function listProjectTypes(projectId: string, signal?: AbortSignal) {
  return apiFetch<ProjectEntityType[]>(`${base(projectId)}/entity-types`, { signal })
}

export function getProjectTemplate(projectId: string, signal?: AbortSignal) {
  return apiFetch<ProjectTemplate>(`${base(projectId)}/template`, { signal })
}

/** Writes the starter types for this project's kind. Refused once the project has any type of its own. */
export function applyProjectTemplate(projectId: string) {
  return apiFetch<ProjectEntityType[]>(`${base(projectId)}/template`, { method: 'POST' })
}

export function createProjectType(projectId: string, input: ProjectTypeInput) {
  return apiFetch<ProjectEntityType>(`${base(projectId)}/entity-types`, {
    method: 'POST',
    body: JSON.stringify(input),
  })
}

/** A copy of a universe type template as a new type of this project (#283). No link back to the template. */
export function createProjectTypeFromTemplate(
  projectId: string,
  input: { templateId: string; name: string | null },
) {
  return apiFetch<ProjectEntityType>(`${base(projectId)}/entity-types/from-template`, {
    method: 'POST',
    body: JSON.stringify(input),
  })
}

export function saveProjectType(projectId: string, typeId: string, input: ProjectTypeInput) {
  return apiFetch<ProjectEntityType>(`${base(projectId)}/entity-types/${typeId}`, {
    method: 'PUT',
    body: JSON.stringify(input),
  })
}

export function deleteProjectType(projectId: string, typeId: string) {
  return apiFetch<void>(`${base(projectId)}/entity-types/${typeId}`, { method: 'DELETE' })
}

export function addProjectField(projectId: string, typeId: string, input: ProjectFieldInput) {
  return apiFetch<ProjectEntityType>(`${base(projectId)}/entity-types/${typeId}/fields`, {
    method: 'POST',
    body: JSON.stringify(input),
  })
}

export function deleteProjectField(projectId: string, typeId: string, fieldId: string) {
  return apiFetch<void>(`${base(projectId)}/entity-types/${typeId}/fields/${fieldId}`, {
    method: 'DELETE',
  })
}

/** One page of a project's entries, or of one type's, and the total that match (#196, #557). */
export function listProjectEntities(
  projectId: string,
  typeId?: string,
  signal?: AbortSignal,
  page?: {
    skip: number
    take: number
    q?: string
    sort?: string
    includeDescendants?: boolean
    exact?: boolean
    fields?: string[]
  },
) {
  const params = new URLSearchParams()
  if (typeId) params.set('typeId', typeId)
  if (page) {
    params.set('skip', String(page.skip))
    params.set('take', String(page.take))
    if (page.q) params.set('q', page.q)
    if (page.sort) params.set('sort', page.sort)
    if (page.includeDescendants) params.set('includeDescendants', 'true')
    if (page.exact && page.q) params.set('exact', 'true')
    for (const field of page.fields ?? []) params.append('field', field)
  }
  const query = params.toString() ? `?${params.toString()}` : ''
  return apiFetch<ProjectEntityPage>(`${base(projectId)}/entities${query}`, { signal })
}

/** Every entry of the project the list matches under these filters, as ids and names with no page: what Select all reads. */
export function listProjectEntityIds(
  projectId: string,
  typeId: string | undefined,
  filters: { q?: string; includeDescendants?: boolean; exact?: boolean; fields?: string[] },
  signal?: AbortSignal,
) {
  const params = new URLSearchParams()
  if (typeId) params.set('typeId', typeId)
  if (filters.q) params.set('q', filters.q)
  if (filters.includeDescendants) params.set('includeDescendants', 'true')
  if (filters.exact && filters.q) params.set('exact', 'true')
  for (const field of filters.fields ?? []) params.append('field', field)
  return apiFetch<EntryIds>(`${base(projectId)}/entities/ids?${params.toString()}`, { signal })
}

export function getProjectEntity(projectId: string, entityId: string, signal?: AbortSignal) {
  return apiFetch<ProjectEntityDetail>(`${base(projectId)}/entities/${entityId}`, { signal })
}

export function createProjectEntity(projectId: string, input: ProjectEntityInput) {
  return apiFetch<ProjectEntityDetail>(`${base(projectId)}/entities`, {
    method: 'POST',
    body: JSON.stringify(input),
  })
}

export function saveProjectEntity(projectId: string, entityId: string, input: ProjectEntityInput) {
  return apiFetch<ProjectEntityDetail>(`${base(projectId)}/entities/${entityId}`, {
    method: 'PUT',
    body: JSON.stringify(input),
  })
}

export function deleteProjectEntity(projectId: string, entityId: string) {
  return apiFetch<void>(`${base(projectId)}/entities/${entityId}`, { method: 'DELETE' })
}

/** Copies a lore entity's values onto the entry; the lore entity itself is only read. */
export function importLoreEntity(
  projectId: string,
  entityId: string,
  loreEntityId: string,
  expectedVersion: number | null,
) {
  return apiFetch<ProjectEntityImport>(`${base(projectId)}/entities/${entityId}/import-lore`, {
    method: 'POST',
    body: JSON.stringify({ loreEntityId, expectedVersion }),
  })
}

/** Moves several of the project's entries to the universe's Trash together, all or nothing. */
export function bulkTrashProjectEntities(projectId: string, entityIds: string[]) {
  return apiFetch<{ trashed: number }>(`${base(projectId)}/entities/bulk-trash`, {
    method: 'POST',
    body: JSON.stringify({ entityIds }),
  })
}
