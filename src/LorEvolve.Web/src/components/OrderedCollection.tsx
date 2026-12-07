import { useState, type ComponentProps, type ReactNode } from 'react'
import { FormMessage } from './FormMessage'
import { NameSummaryDrawer } from './NameSummaryDrawer'
import { PickOneDrawer } from './PickOneDrawer'
import { ReadGate } from './ReadGate'
import { useI18n } from '../i18n'
import { confirmDelete } from '../lib/confirm'
import { useLoadedList } from '../lib/useLoadedList'

type DrawerProps = ComponentProps<typeof NameSummaryDrawer>

/** What the create or rename drawer says and does, for the group being edited. */
type Editor = Pick<DrawerProps, 'testId' | 'eyebrow' | 'title' | 'initial'> & {
  save: DrawerProps['onSave']
}

/** What the add drawer says and does, for the group being added to. */
type Picker = Omit<
  ComponentProps<typeof PickOneDrawer>,
  'submitLabel' | 'failed' | 'onClose' | 'onAdd'
> & { add: (value: string) => Promise<unknown> }

/**
 * An ordered collection screen (#682), as Cinema Sagas and Comic collections are: one read, its loading and failure
 * states, the name and summary drawer, the pick one drawer and the delete confirm. Every change reads again. The
 * screen draws its own groups from `children`, with `OrderedCollectionRow`. `read` must be stable (a `useCallback`).
 */
export function OrderedCollection<TData, TEdit, TAdd>({
  testId,
  failedTestId,
  read,
  words,
  editor,
  picker,
  toolbar,
  children,
}: {
  testId: string
  failedTestId: string
  read: (signal?: AbortSignal) => Promise<TData>
  words: { loading: string; failed: string; deleteMessage: string }
  editor: (editing: TEdit) => Editor
  picker: (adding: TAdd, data: TData) => Picker
  /** Above a failed change's message. */
  toolbar?: (edit: (editing: TEdit) => void) => ReactNode
  children: (screen: {
    data: TData
    busy: boolean
    run: (work: () => Promise<unknown>) => void
    edit: (editing: TEdit) => void
    add: (adding: TAdd) => void
    confirmDelete: (title: string, confirmLabel: string, action: () => Promise<unknown>) => void
  }) => ReactNode
}) {
  const { t } = useI18n()
  const [editing, setEditing] = useState<TEdit | null>(null)
  const [adding, setAdding] = useState<TAdd | null>(null)
  const { data, failed, busy, refresh, run } = useLoadedList(read, words.failed)

  if (data === null) {
    return (
      <ReadGate
        load={failed ? { kind: 'error', message: failed } : { kind: 'loading' }}
        loading={{ text: words.loading }}
        error={{ onRetry: () => void refresh(), testId: failedTestId }}
      >
        {() => null}
      </ReadGate>
    )
  }

  const drawer = editing === null ? null : editor(editing)
  const pick = adding === null ? null : picker(adding, data)

  return (
    <div data-testid={testId}>
      {toolbar?.(setEditing)}

      {failed ? <FormMessage>{failed}</FormMessage> : null}

      {children({
        data,
        busy,
        run,
        edit: setEditing,
        add: setAdding,
        confirmDelete: (title, confirmLabel, action) =>
          void confirmDelete({ title, message: words.deleteMessage, confirmLabel }, () =>
            action().then(refresh),
          ),
      })}

      {drawer ? (
        <NameSummaryDrawer
          {...drawer}
          words={{
            save: t('projects.common.save'),
            saving: t('projects.common.saving'),
            name: t('projects.common.name'),
            summary: t('projects.common.summary'),
            leave: t('projects.common.leave'),
            failed: words.failed,
          }}
          onClose={() => setEditing(null)}
          onSave={(input) =>
            drawer
              .save(input)
              .then(refresh)
              .then(() => setEditing(null))
          }
        />
      ) : null}

      {pick ? (
        <PickOneDrawer
          {...pick}
          submitLabel={t('projects.common.add')}
          failed={words.failed}
          onClose={() => setAdding(null)}
          onAdd={(value) =>
            pick
              .add(value)
              .then(refresh)
              .then(() => setAdding(null))
          }
        />
      ) : null}
    </div>
  )
}
