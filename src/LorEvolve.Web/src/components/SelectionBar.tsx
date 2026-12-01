import type { ReactNode, RefObject } from 'react'
import { useI18n } from '../i18n'
import { ActionBar } from './ActionBar'
import { Button } from './Button'

/**
 * The bar while selecting (Lore, Trash): how many are selected, the screen's own action, then Select page, Select all
 * (when `onSelectAll` is given), Clear and Done. The caller passes its words, test ids and focus refs. Catalogue: docs/design/ui-components.md.
 */
export function SelectionBar({
  className,
  status,
  action,
  selectedCount,
  pageCount,
  selectPage,
  clearSelection,
  onDone,
  selectPageRef,
  onSelectAll,
  selectAllBusy,
  totalCount,
  notice,
  labels,
  testIds,
}: {
  className: string
  status: ReactNode
  /** The screen's own action on the selection, first in the row. */
  action: ReactNode
  selectedCount: number
  pageCount: number
  selectPage: () => void
  clearSelection: () => void
  onDone: () => void
  selectPageRef?: RefObject<HTMLButtonElement | null>
  /** Select all of the dataset, not just the page. The button shows only when this is given. */
  onSelectAll?: () => void
  selectAllBusy?: boolean
  /** Every row of the dataset, when known: Select all is off once all of them are selected. */
  totalCount?: number
  /** A line in the status region, for example that the selection was cleared. */
  notice?: ReactNode
  labels: { selectPage: string; clear: string; selectAll?: string }
  testIds: {
    bar: string
    count: string
    selectPage: string
    clear: string
    done: string
    selectAll?: string
  }
}) {
  const { t } = useI18n()
  return (
    <ActionBar
      className={className}
      testId={testIds.bar}
      statusTestId={testIds.count}
      status={
        notice ? (
          <>
            {status} {notice}
          </>
        ) : (
          status
        )
      }
    >
      {action}
      <Button
        tone="secondary"
        ref={selectPageRef}
        onClick={selectPage}
        disabled={pageCount === 0 || selectedCount === pageCount}
        data-testid={testIds.selectPage}
      >
        {labels.selectPage}
      </Button>
      {onSelectAll ? (
        <Button
          tone="secondary"
          onClick={onSelectAll}
          busy={selectAllBusy ?? false}
          disabled={totalCount !== undefined && selectedCount >= totalCount}
          data-testid={testIds.selectAll}
        >
          {labels.selectAll}
        </Button>
      ) : null}
      <Button
        tone="text"
        onClick={clearSelection}
        disabled={selectedCount === 0}
        data-testid={testIds.clear}
      >
        {labels.clear}
      </Button>
      <Button tone="secondary" onClick={onDone} data-testid={testIds.done}>
        {t('shell.actions.done')}
      </Button>
    </ActionBar>
  )
}
