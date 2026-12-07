import type { Dictionary } from '../../en'

const projectsSagas: Dictionary['projects']['sagas'] = {
  viewsLabel: 'Vistas de cinema',
  projectsView: 'Projetos',
  sagasView: 'Sagas',
  loading: 'A ler as sagas.',
  failed: 'Não foi possível ler as sagas.',
  newSaga: 'Nova saga',
  newPhase: 'Nova fase',
  editSaga: 'Editar saga',
  editPhase: 'Editar fase',
  newPhaseNamed: 'Nova fase em {name}',
  editSagaNamed: 'Editar saga {name}',
  editPhaseNamed: 'Editar fase {name}',
  sagaEyebrow: 'Saga',
  phaseEyebrow: 'Fase de {saga}',
  empty: 'Ainda não há sagas.',
  emptyHint:
    'Uma saga junta filmes e séries em fases, pela ordem de estreia. Os projetos ficam como estão.',
  noPhases: 'Ainda não há fases.',
  noMembers: 'Ainda não há produções nesta fase.',
  deleteSaga: 'Apagar saga',
  deletePhase: 'Apagar fase',
  deleteSagaTitle: 'Apagar a saga {name}?',
  deletePhaseTitle: 'Apagar a fase {name}?',
  deleteMessage: 'As fases e a ordem desaparecem. Todos os filmes e séries ficam, em Sem fase.',
  remove: 'Tirar da fase',
  unassigned: 'Sem fase',
  unassignedHint: 'Filmes e séries que não estão em nenhuma fase.',
  noUnassigned: 'Todos os filmes e séries estão numa fase.',
  addToPhase: 'Pôr numa fase',
  addTitle: 'Pôr {name} numa fase',
  phase: 'Fase',
  choosePhase: 'Escolha uma fase',
  needsPhase: 'Crie primeiro uma saga e uma fase.',
}

export default projectsSagas
