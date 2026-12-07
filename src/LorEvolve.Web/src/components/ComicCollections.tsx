import { useCallback } from 'react'
import { t, useI18n } from '../i18n'
import { useUniverseAccess } from '../universes/access'
import {
  addComicEntry,
  comicLevel,
  comicName,
  createComicCollection,
  deleteComicCollection,
  listComicCollections,
  moveComicCollection,
  moveComicEntry,
  removeComicEntry,
  saveComicCollection,
  type ComicCollection,
  type ComicCollectionKind,
  type Editing,
} from '../projects/comicCollections'
import { WORDS } from '../projects/comicCollectionWords'
import { collectionRowIds } from '../projects/collectionRowIds'
import { projectPath } from '../projects/sections'
import { OrderedCollection } from './OrderedCollection'
import { OrderedCollectionRow } from './OrderedCollectionRow'
import { NewButton } from './NewButton'
import { PageHeader } from './PageHeader'
import { Section } from './Section'
import { QuietNote } from './QuietNote'

const ARCS_AND_EVENTS: ComicCollectionKind[] = ['story-arc', 'event']

/**
 * Comic Story Arcs and Events (#296): ordered references to issues and chapters across this universe's
 * comics. Every action here changes only the collection or an entry; an entry row opens the original node.
 * With `projectId` it shows that Comic project's Volumes (#297) instead. Without edit access it only reads.
 */
export function ComicCollections({
  universeId,
  projectId,
}: {
  universeId: string
  projectId?: string
}) {
  useI18n()
  const canEdit = useUniverseAccess().editContent
  const read = useCallback(
    (signal?: AbortSignal) => listComicCollections(universeId, signal, projectId),
    [universeId, projectId],
  )
  const kinds: ComicCollectionKind[] = projectId ? ['volume'] : ARCS_AND_EVENTS

  return (
    <OrderedCollection
      testId="comic-collections"
      failedTestId="comic-collections-failed"
      read={read}
      words={{
        loading: t('projects.comics.loading'),
        failed: t('projects.comics.failed'),
        deleteMessage: t('projects.comics.deleteMessage'),
      }}
      editor={({ kind, collection }: Editing) => ({
        testId: 'comic-collection-drawer',
        eyebrow: t(WORDS[kind].eyebrow),
        title: collection ? t('projects.comics.edit') : t(WORDS[kind].add),
        initial: collection,
        save: (input) =>
          collection
            ? saveComicCollection(universeId, collection.id, {
                ...input,
                expectedVersion: collection.version,
              })
            : createComicCollection(universeId, { ...input, kind, projectId }),
      })}
      picker={(collection: ComicCollection, data) => ({
        testId: 'comic-entry-drawer',
        titleId: 'comic-entry-drawer-heading',
        title: t('projects.comics.addTitle', { name: collection.name }),
        label: t('projects.comics.part'),
        choose: t('projects.comics.choosePart'),
        options: data.candidates
          .filter((node) => !collection.entries.some((entry) => entry.nodeId === node.nodeId))
          .map((node) => ({
            value: node.nodeId,
            label: `${node.projectName} - ${comicLevel(node)} ${comicName(node)}`,
          })),
        emptyText: t('projects.comics.noCandidates'),
        selectTestId: 'comic-entry-drawer-node',
        submitTestId: 'comic-entry-drawer-save',
        add: (nodeId) => addComicEntry(universeId, collection.id, nodeId),
      })}
    >
      {({ data, busy, run, edit, add, confirmDelete }) =>
        kinds.map((kind) => {
          const ofKind = data.collections.filter((collection) => collection.kind === kind)
          return (
            <Section key={kind} testId={`comic-collections-${kind}`}>
              <PageHeader
                level={2}
                size="panel"
                title={t(WORDS[kind].title)}
                actions={
                  canEdit ? (
                    <NewButton
                      tone="secondary"
                      size="sm"
                      data-testid={`comic-collection-add-${kind}`}
                      onClick={() => edit({ kind, collection: null })}
                    >
                      {t(WORDS[kind].add)}
                    </NewButton>
                  ) : null
                }
              />

              {ofKind.length === 0 ? (
                <QuietNote spacing="flush">{t(WORDS[kind].none)}</QuietNote>
              ) : (
                <ul className="types__list">
                  {ofKind.map((collection, index) => (
                    <OrderedCollectionRow
                      key={collection.id}
                      name={collection.name}
                      // The heading reads as it always did, its number first: "1: Volume One".
                      heading={{ level: 3, prefix: index + 1 }}
                      count={t(WORDS[kind].eyebrow)}
                      ids={{
                        ...collectionRowIds('comic-collection', collection.id),
                        add: `comic-collection-entry-new-${collection.id}`,
                        toggle: `comic-collection-${collection.id}-toggle`,
                      }}
                      place={{ index, count: ofKind.length }}
                      busy={busy}
                      {...(canEdit && {
                        onMove: (next: number) =>
                          run(() => moveComicCollection(universeId, collection.id, next)),
                        onAdd: () => add(collection),
                        onEdit: () => edit({ kind, collection }),
                        onDelete: () =>
                          confirmDelete(
                            t('projects.comics.deleteTitle', { name: collection.name }),
                            t('projects.comics.delete'),
                            () => deleteComicCollection(universeId, collection.id),
                          ),
                      })}
                      words={{
                        addChild: t('projects.comics.addEntry'),
                        addChildLabel: t('projects.comics.addEntryLabel', {
                          name: collection.name,
                        }),
                        edit: t('projects.comics.edit'),
                        editLabel: t('projects.comics.editLabel', { name: collection.name }),
                        deleteLabel: t('projects.comics.delete'),
                        more: t('projects.common.more', { name: collection.name }),
                      }}
                      summary={collection.summary}
                      summaryClass="types__description prose"
                      emptyText={t('projects.comics.noEntries')}
                    >
                      {collection.entries.map((entry, entryIndex) => {
                        const id = `${collection.id}-${entry.nodeId}`
                        return (
                          <OrderedCollectionRow
                            key={entry.nodeId}
                            name={
                              entry.available ? comicName(entry) : t('projects.comics.unavailable')
                            }
                            to={
                              entry.available
                                ? `${projectPath(entry.projectId, 'structure', universeId)}?node=${entry.nodeId}`
                                : undefined
                            }
                            linkTestId={`comic-entry-link-${id}`}
                            heading={{ level: 4 }}
                            lead={<span aria-hidden="true">{entryIndex + 1}</span>}
                            count={
                              entry.available ? (
                                <>
                                  <bdi>{entry.projectName}</bdi> · {comicLevel(entry)}
                                </>
                              ) : undefined
                            }
                            ids={collectionRowIds('comic-entry', id)}
                            place={{ index: entryIndex, count: collection.entries.length }}
                            busy={busy}
                            {...(canEdit && {
                              onMove: entry.available
                                ? (next: number) =>
                                    run(() =>
                                      moveComicEntry(universeId, collection.id, entry.nodeId, next),
                                    )
                                : undefined,
                              onRemove: () =>
                                run(() =>
                                  removeComicEntry(universeId, collection.id, entry.nodeId),
                                ),
                            })}
                            words={{
                              remove: t('projects.comics.remove'),
                              more: t('projects.common.more', { name: comicName(entry) }),
                              actionsName: comicName(entry),
                            }}
                          />
                        )
                      })}
                    </OrderedCollectionRow>
                  ))}
                </ul>
              )}
            </Section>
          )
        })
      }
    </OrderedCollection>
  )
}
