import { Children, type ComponentProps, type ReactNode } from 'react'
import { FolderInput } from 'lucide-react'
import { ActionMenuItem } from './ActionMenu'
import { Button } from './Button'
import { QuietNote } from './QuietNote'
import { TypeRow } from './TypeRow'
import { TypeRowActions } from './TypeRowActions'
import { useFold } from './fold'
import { useI18n } from '../i18n'

/**
 * One row of an ordered collection (#682): a saga, a phase, a comic collection, or something placed in one. A handler
 * given is a verb the row offers; none given and no `ids.toggle`, the row only reads. `action` is one plain button in
 * place of the verbs, for something not placed yet. `emptyText` makes the row a group: its summary, then its
 * `children` rows or that note. With `ids.toggle` the group's body folds, starting open.
 */
export function OrderedCollectionRow({
  name,
  ids,
  place,
  busy,
  onMove,
  onAdd,
  onEdit,
  onDelete,
  onRemove,
  action,
  words = {},
  summary,
  summaryClass = 'prose',
  emptyText,
  ordered,
  listTestId,
  children,
  ...row
}: Pick<
  ComponentProps<typeof TypeRow>,
  'name' | 'to' | 'linkTestId' | 'heading' | 'lead' | 'count'
> & {
  /** `menu` is required by any handler or `toggle`: they bring the menu. */
  ids: { row: string } & Partial<
    Record<'up' | 'down' | 'menu' | 'edit' | 'del' | 'add' | 'remove' | 'toggle', string>
  >
  place?: { index: number; count: number }
  busy?: boolean
  onMove?: (place: number) => void
  onAdd?: () => void
  onEdit?: () => void
  onDelete?: () => void
  onRemove?: () => void
  action?: ComponentProps<typeof Button> & { 'data-testid': string }
  /** `actionsName` names the verbs when the row shows something else, as an entry that is gone does. */
  words?: ComponentProps<typeof TypeRowActions>['words'] &
    Partial<Record<'deleteLabel' | 'remove' | 'actionsName', string>>
  summary?: string | null
  summaryClass?: string
  emptyText?: string
  /** The group's rows are numbered in order: an `ol` rather than a `ul`. */
  ordered?: boolean
  listTestId?: string
  children?: ReactNode
}) {
  const { t } = useI18n()
  const { open, setOpen, ref, bodyId } = useFold<HTMLLIElement>(true)
  const folds = ids.toggle !== undefined
  const List = ordered ? 'ol' : 'ul'

  const verbs =
    onMove || onAdd || onEdit || onDelete || onRemove || folds ? (
      <TypeRowActions
        name={words.actionsName ?? name}
        sibling={onMove && place ? { ...place, busy: !!busy, to: onMove } : undefined}
        moveTestIds={ids.up && ids.down ? { up: ids.up, down: ids.down } : undefined}
        addChild={onAdd ? { onAdd, testId: ids.add! } : undefined}
        onEdit={onEdit}
        editTestId={ids.edit}
        fold={
          folds
            ? {
                open,
                count: 0,
                onToggle: () => setOpen(!open),
                testId: ids.toggle!,
                controls: bodyId,
                label: name,
              }
            : undefined
        }
        words={{
          ...words,
          first: t('projects.common.alreadyFirst'),
          last: t('projects.common.alreadyLast'),
        }}
        menuItems={
          onRemove ? (
            <ActionMenuItem
              icon={FolderInput}
              disabled={busy}
              testId={ids.remove}
              onClick={onRemove}
            >
              {words.remove}
            </ActionMenuItem>
          ) : undefined
        }
        onDelete={onDelete}
        deleteLabel={words.deleteLabel}
        deleteTestId={ids.del}
        menuTestId={ids.menu!}
      />
    ) : undefined

  const body =
    emptyText !== undefined ? (
      <>
        {summary ? <p className={summaryClass}>{summary}</p> : null}
        {Children.count(children) === 0 ? (
          <QuietNote spacing="flush">{emptyText}</QuietNote>
        ) : (
          <List className="types__list" data-testid={listTestId}>
            {children}
          </List>
        )}
      </>
    ) : null

  return (
    <TypeRow
      {...row}
      ref={folds ? ref : undefined}
      testId={ids.row}
      name={name}
      actions={action ? <Button tone="secondary" size="sm" {...action} /> : verbs}
    >
      {folds ? (
        <div id={bodyId} hidden={!open} data-fold={bodyId}>
          {body}
        </div>
      ) : (
        body
      )}
    </TypeRow>
  )
}
