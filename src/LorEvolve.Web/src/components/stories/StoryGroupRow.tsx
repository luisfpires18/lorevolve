import { useId, type ReactNode } from 'react'
import { useUniverseAccess } from '../../universes/access'
import { NewButton } from '../NewButton'
import { QuietNote } from '../QuietNote'
import { TypeRow } from '../TypeRow'
import { TypeRowActions } from '../TypeRowActions'
import { useFold } from '../fold'

const IDS = {
  arc: { count: 'arc-chapter-count', summary: 'arc-description', add: 'arc-new-chapter' },
  chapter: { count: 'chapter-scene-count', summary: 'chapter-summary', add: 'chapter-new-scene' },
}

/**
 * One arc or chapter of a story (ADR 0070) as a types row: a heading - "Arc 2: Fall of the King", "Chapter 2: Ashes",
 * the number from its position and the name as written - its description or summary, and its chapters or scenes
 * beneath it, folded but for the one arc and the one chapter a story opens on. Its publication control comes first, then
 * Add chapter or Add scene (it opens the fold first) and Edit; the moves, `menuItems` (a chapter's moves into another
 * arc or out of every arc) and Delete, last, are in its menu, named with it. Ids and test ids start with `noun`.
 */
export function StoryGroupRow({
  noun,
  id,
  title,
  index,
  count,
  titleLevel,
  number,
  label,
  countLabel,
  summary,
  empty,
  words,
  publication,
  menuItems,
  onMove,
  onAdd,
  onEdit,
  onDelete,
  startsOpen,
  children,
}: {
  noun: 'arc' | 'chapter'
  id: string
  title: string
  /** The place among its siblings, from 0: its number, plus one. */
  index: number
  count: number
  titleLevel: 3 | 4
  number: string
  /** The number and title in words, "Arc 2: Fall of the King", for the fold and the menu. */
  label: string
  countLabel?: string
  summary: string | null
  /** Drawn instead of the children while it holds nothing. */
  empty?: string
  /** `editLabel` names Edit with the row, "Edit Arc 2: Fall of the King". */
  words: { add: string; edit: string; editLabel: string; more: string; delete: string }
  publication?: ReactNode
  menuItems?: ReactNode[]
  onMove: (by: -1 | 1) => void
  onAdd: () => void
  onEdit: () => void
  onDelete: () => void
  startsOpen: boolean
  children: ReactNode
}) {
  const access = useUniverseAccess()
  const headingId = useId()
  const { open, setOpen, ref, bodyId } = useFold<HTMLLIElement>(startsOpen)

  return (
    <TypeRow
      ref={ref}
      id={`${noun}-${id}`}
      tabIndex={-1}
      data-title={title}
      data-open={open ? 'true' : undefined}
      testId={noun}
      name={title}
      heading={{
        level: titleLevel,
        id: headingId,
        testId: `${noun}-heading`,
        prefix: <span data-testid={`${noun}-number`}>{number}</span>,
      }}
      count={countLabel}
      countTestId={IDS[noun].count}
      actions={
        <>
          {publication}
          {access.editContent ? (
            <NewButton
              tone="secondary"
              onClick={() => {
                setOpen(true)
                onAdd()
              }}
              aria-describedby={headingId}
              data-testid={IDS[noun].add}
            >
              {words.add}
            </NewButton>
          ) : null}
          <TypeRowActions
            name={title}
            sibling={
              access.editContent
                ? { index, count, busy: false, to: (next) => onMove(next < index ? -1 : 1) }
                : undefined
            }
            moveTestIds={{ up: `${noun}-move-up`, down: `${noun}-move-down` }}
            onEdit={access.editContent ? onEdit : undefined}
            editTestId={`${noun}-edit`}
            fold={{
              open: open,
              count: 0,
              onToggle: () => setOpen(!open),
              testId: `${noun}-toggle`,
              controls: bodyId,
              label,
            }}
            words={{ edit: words.edit, editLabel: words.editLabel, more: words.more }}
            menuItems={access.editContent && menuItems?.length ? menuItems : undefined}
            onDelete={access.editContent ? onDelete : undefined}
            deleteLabel={words.delete}
            deleteTestId={`${noun}-delete`}
            menuTestId={`${noun}-actions`}
          />
        </>
      }
    >
      <div id={bodyId} hidden={!open} data-fold={bodyId}>
        {summary ? (
          <p className="types__description prose" data-testid={IDS[noun].summary}>
            {summary}
          </p>
        ) : null}
        {empty ? (
          <QuietNote spacing="flush" testId={`${noun}-empty`}>
            {empty}
          </QuietNote>
        ) : (
          children
        )}
      </div>
    </TypeRow>
  )
}
