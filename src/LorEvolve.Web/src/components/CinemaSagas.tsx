import { useCallback } from 'react'
import { EmptyState } from './EmptyState'
import { t, useI18n } from '../i18n'
import {
  addMember,
  createPhase,
  createSaga,
  deletePhase,
  deleteSaga,
  listSagas,
  moveMember,
  movePhase,
  moveSaga,
  productionRow,
  removeMember,
  savePhase,
  saveSaga,
  type CinemaProduction,
  type CinemaSagas as Sagas,
  type Editing,
} from '../projects/sagas'
import { collectionRowIds } from '../projects/collectionRowIds'
import { OrderedCollection } from './OrderedCollection'
import { OrderedCollectionRow } from './OrderedCollectionRow'
import { PageHeader } from './PageHeader'
import { Section } from './Section'
import { QuietNote } from './QuietNote'
import { NewButton } from './NewButton'
import { FormActions } from './FormActions'

const phasesOf = (data: Sagas) =>
  data.sagas.flatMap((saga) => saga.phases.map((phase) => ({ saga, phase })))

/**
 * Cinema Sagas and Phases (#289): a universe's release order across its independent films and series. Every action
 * here changes only the saga, the phase or a membership; a production row opens the original project.
 */
export function CinemaSagas({ universeId }: { universeId: string }) {
  useI18n()
  const read = useCallback((signal?: AbortSignal) => listSagas(universeId, signal), [universeId])

  return (
    <OrderedCollection
      testId="cinema-sagas"
      failedTestId="sagas-failed"
      read={read}
      words={{
        loading: t('projects.sagas.loading'),
        failed: t('projects.sagas.failed'),
        deleteMessage: t('projects.sagas.deleteMessage'),
      }}
      editor={({ saga, phase, forPhase }: Editing) => ({
        testId: 'saga-drawer',
        eyebrow:
          forPhase && saga
            ? t('projects.sagas.phaseEyebrow', { saga: saga.name })
            : t('projects.sagas.sagaEyebrow'),
        title: forPhase
          ? t(phase ? 'projects.sagas.editPhase' : 'projects.sagas.newPhase')
          : t(saga ? 'projects.sagas.editSaga' : 'projects.sagas.newSaga'),
        initial: forPhase ? phase : saga,
        save: (input) => {
          const change = { ...input, expectedVersion: (forPhase ? phase : saga)?.version }
          if (!forPhase)
            return saga ? saveSaga(universeId, saga.id, change) : createSaga(universeId, input)
          return phase
            ? savePhase(universeId, saga!.id, phase.id, change)
            : createPhase(universeId, saga!.id, input)
        },
      })}
      picker={(production: CinemaProduction, data) => ({
        testId: 'saga-add-drawer',
        titleId: 'saga-add-heading',
        title: t('projects.sagas.addTitle', { name: production.name }),
        label: t('projects.sagas.phase'),
        choose: t('projects.sagas.choosePhase'),
        options: phasesOf(data).map(({ saga, phase }) => ({
          value: phase.id,
          label: `${saga.name} / ${phase.name}`,
        })),
        selectTestId: 'saga-add-phase',
        submitTestId: 'saga-add-save',
        add: (phaseId) => {
          const choice = phasesOf(data).find(({ phase }) => phase.id === phaseId)!
          return addMember(universeId, choice.saga.id, phaseId, production.projectId)
        },
      })}
      toolbar={(edit) => (
        <FormActions inline>
          <NewButton
            data-testid="saga-new"
            onClick={() => edit({ saga: null, phase: null, forPhase: false })}
          >
            {t('projects.sagas.newSaga')}
          </NewButton>
        </FormActions>
      )}
    >
      {({ data, busy, run, edit, add, confirmDelete }) => {
        const noPhase = phasesOf(data).length === 0
        return (
          <>
            {data.sagas.length === 0 ? (
              <EmptyState
                title={t('projects.sagas.empty')}
                hint={t('projects.sagas.emptyHint')}
                testId="sagas-empty"
              />
            ) : (
              <ol className="types__list">
                {data.sagas.map((saga, sagaIndex) => (
                  <OrderedCollectionRow
                    key={saga.id}
                    name={saga.name}
                    ids={{
                      ...collectionRowIds('saga', saga.id),
                      add: `saga-phase-new-${saga.id}`,
                    }}
                    place={{ index: sagaIndex, count: data.sagas.length }}
                    busy={busy}
                    onMove={(next) => run(() => moveSaga(universeId, saga.id, next))}
                    onAdd={() => edit({ saga, phase: null, forPhase: true })}
                    onEdit={() => edit({ saga, phase: null, forPhase: false })}
                    onDelete={() =>
                      confirmDelete(
                        t('projects.sagas.deleteSagaTitle', { name: saga.name }),
                        t('projects.sagas.deleteSaga'),
                        () => deleteSaga(universeId, saga.id),
                      )
                    }
                    words={{
                      addChild: t('projects.sagas.newPhase'),
                      addChildLabel: t('projects.sagas.newPhaseNamed', { name: saga.name }),
                      edit: t('projects.sagas.editSaga'),
                      editLabel: t('projects.sagas.editSagaNamed', { name: saga.name }),
                      deleteLabel: t('projects.sagas.deleteSaga'),
                    }}
                    summary={saga.summary}
                    emptyText={t('projects.sagas.noPhases')}
                    ordered
                  >
                    {saga.phases.map((phase, phaseIndex) => (
                      <OrderedCollectionRow
                        key={phase.id}
                        name={phase.name}
                        ids={collectionRowIds('phase', phase.id)}
                        place={{ index: phaseIndex, count: saga.phases.length }}
                        busy={busy}
                        onMove={(next) => run(() => movePhase(universeId, saga.id, phase.id, next))}
                        onEdit={() => edit({ saga, phase, forPhase: true })}
                        onDelete={() =>
                          confirmDelete(
                            t('projects.sagas.deletePhaseTitle', { name: phase.name }),
                            t('projects.sagas.deletePhase'),
                            () => deletePhase(universeId, saga.id, phase.id),
                          )
                        }
                        words={{
                          edit: t('projects.sagas.editPhase'),
                          editLabel: t('projects.sagas.editPhaseNamed', { name: phase.name }),
                          deleteLabel: t('projects.sagas.deletePhase'),
                        }}
                        summary={phase.summary}
                        emptyText={t('projects.sagas.noMembers')}
                        ordered
                        listTestId={`phase-members-${phase.id}`}
                      >
                        {phase.members.map((member, memberIndex) => (
                          <OrderedCollectionRow
                            key={member.projectId}
                            {...productionRow(universeId, member)}
                            ids={{
                              ...collectionRowIds('member', member.projectId),
                              row: `phase-member-${member.projectId}`,
                            }}
                            place={{ index: memberIndex, count: phase.members.length }}
                            busy={busy}
                            onMove={(next) =>
                              run(() =>
                                moveMember(universeId, saga.id, phase.id, member.projectId, next),
                              )
                            }
                            onRemove={() =>
                              run(() =>
                                removeMember(universeId, saga.id, phase.id, member.projectId),
                              )
                            }
                            words={{ remove: t('projects.sagas.remove') }}
                          />
                        ))}
                      </OrderedCollectionRow>
                    ))}
                  </OrderedCollectionRow>
                ))}
              </ol>
            )}

            <Section testId="sagas-unassigned">
              <PageHeader
                level={2}
                size="panel"
                title={t('projects.sagas.unassigned')}
                lede={t('projects.sagas.unassignedHint')}
              />
              {data.unassigned.length === 0 ? (
                <QuietNote spacing="flush">{t('projects.sagas.noUnassigned')}</QuietNote>
              ) : (
                <ul className="types__list">
                  {data.unassigned.map((production) => (
                    <OrderedCollectionRow
                      key={production.projectId}
                      {...productionRow(universeId, production)}
                      ids={{ row: `unassigned-${production.projectId}` }}
                      action={{
                        children: t('projects.sagas.addToPhase'),
                        'data-testid': `unassigned-add-${production.projectId}`,
                        disabled: busy || noPhase,
                        title: noPhase ? t('projects.sagas.needsPhase') : undefined,
                        onClick: () => add(production),
                      }}
                    />
                  ))}
                </ul>
              )}
            </Section>
          </>
        )
      }}
    </OrderedCollection>
  )
}
