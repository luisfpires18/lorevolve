import { Trash2 } from 'lucide-react'
import { useI18n } from '../../i18n'
import type { useLoreSelection } from '../../lore/useLoreSelection'
import { Button } from '../Button'
import { SelectionBar } from '../SelectionBar'

type Selection = ReturnType<typeof useLoreSelection>

/** The bar while selecting: how many are selected, Delete permanently (owner), Move to Trash, Select page, Select all, Clear and Done. */
export function LoreSelectBar({
  isSelecting,
  isTrashing,
  progress,
  isSelectingAll,
  pageItems,
  selected,
  totalCount,
  clearedNotice,
  problem,
  selectPage,
  selectAll,
  clearSelection,
  stopSelecting,
  trashSelected,
  eraseSelected,
  canErase,
  isErasing,
}: Pick<
  Selection,
  | 'isSelecting'
  | 'isTrashing'
  | 'progress'
  | 'isSelectingAll'
  | 'pageItems'
  | 'selected'
  | 'totalCount'
  | 'clearedNotice'
  | 'problem'
  | 'selectPage'
  | 'selectAll'
  | 'clearSelection'
  | 'stopSelecting'
  | 'trashSelected'
  | 'eraseSelected'
  | 'canErase'
  | 'isErasing'
>) {
  const { t } = useI18n()
  if (!isSelecting) return null
  return (
    <SelectionBar
      className="lore__selectbar"
      status={
        selected.length === 0
          ? t('lore.page.selectHint')
          : t('lore.page.selected', { n: selected.length })
      }
      action={
        <>
          {canErase && (
            <Button
              icon={Trash2}
              tone="danger-quiet"
              onClick={() => void eraseSelected()}
              disabled={selected.length === 0 || isTrashing}
              aria-busy={isErasing || undefined}
              data-testid="lore-erase-selected"
            >
              {isErasing
                ? progress
                  ? t('lore.page.erase.progress', progress)
                  : t('shell.confirm.permanent.busy')
                : selected.length > 0
                  ? t('lore.page.erase.button', { n: selected.length })
                  : t('shell.confirm.permanent.open')}
            </Button>
          )}
          <Button
            icon={Trash2}
            onClick={() => void trashSelected()}
            disabled={selected.length === 0 || isTrashing}
            aria-busy={(isTrashing && !isErasing) || undefined}
            data-testid="lore-trash-selected"
          >
            {isTrashing && !isErasing
              ? progress
                ? t('lore.page.movingProgress', progress)
                : t('lore.page.moving')
              : selected.length > 0
                ? t('lore.page.moveSelected', { n: selected.length })
                : t('lore.page.moveToTrash')}
          </Button>
        </>
      }
      selectedCount={selected.length}
      pageCount={pageItems.length}
      selectPage={selectPage}
      onSelectAll={() => void selectAll()}
      selectAllBusy={isSelectingAll}
      totalCount={totalCount}
      notice={
        [clearedNotice ? t('shell.actions.cleared') : null, problem].filter(Boolean).join(' ') ||
        undefined
      }
      clearSelection={clearSelection}
      onDone={stopSelecting}
      labels={{
        selectPage: t('lore.page.selectPage'),
        selectAll: t('shell.actions.selectAll'),
        clear: t('lore.page.clearSelection'),
      }}
      testIds={{
        bar: 'lore-selectbar',
        count: 'lore-selected-count',
        selectPage: 'lore-select-page',
        selectAll: 'lore-select-all',
        clear: 'lore-clear-selection',
        done: 'lore-select-done',
      }}
    />
  )
}
