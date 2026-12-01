import type { LiHTMLAttributes, ReactNode, Ref } from 'react'
import { Link } from 'react-router-dom'
import { NestedToggle } from './NestedToggle'
import { TypeIcon } from './TypeIcon'

/**
 * One row of a types list: the head (lead, icon, name with its hidden path, badges, count, then the
 * actions) and the row's body as children. `head` replaces the head, as an inline rename does. `to` makes the name a
 * link, as a film in a saga opens its project. `heading` makes the name a heading of that level, as a story's arcs,
 * chapters and scenes are, with its own id, accessible name, test id and a `prefix` before the name.
 */
export function TypeRow({
  name,
  to,
  linkTestId,
  heading,
  ref,
  icon,
  iconTestId,
  hiddenPath,
  lead,
  badges,
  count,
  countTestId,
  actions,
  head,
  depth,
  nested,
  testId,
  children,
  style,
  ...li
}: Omit<LiHTMLAttributes<HTMLLIElement>, 'children'> & {
  name: string
  to?: string
  linkTestId?: string
  heading?: {
    level: 2 | 3 | 4 | 5 | 6
    id?: string
    label?: string
    testId?: string
    /** Drawn in the heading before the name, then ": ", as an arc's "Arc 2". */
    prefix?: ReactNode
  }
  /** The row itself, for a caller that reads or reveals it. */
  ref?: Ref<HTMLLIElement>
  /** The type's icon key; leave it out for a row with no icon. */
  icon?: string | null
  iconTestId?: string
  /** Said after the name to a screen reader only, such as the parent path. */
  hiddenPath?: string
  lead?: ReactNode
  badges?: ReactNode
  count?: ReactNode
  countTestId?: string
  actions?: ReactNode
  head?: ReactNode
  /** Indents a nested type and sets `data-depth`. */
  depth?: number
  /**
   * The fold of the types nested under this one, in a list that can fold: an object draws the toggle after `lead`, `null`
   * draws a spacer of its width so a type with nothing nested stays in line, and leaving it out draws neither.
   */
  nested?: {
    open: boolean
    count: number
    name: string
    onToggle: () => void
    testId: string
  } | null
  testId?: string
  children?: ReactNode
}) {
  return (
    <li
      ref={ref}
      className="types__row"
      data-testid={testId}
      data-depth={depth}
      style={depth === undefined ? style : { ...style, ['--depth' as string]: Math.min(depth, 6) }}
      {...li}
    >
      {head ?? (
        <div className="types__head">
          {lead}
          {nested ? (
            <NestedToggle
              open={nested.open}
              count={nested.count}
              name={nested.name}
              onToggle={nested.onToggle}
              testId={nested.testId}
            />
          ) : nested === null ? (
            <span className="types__nestedspacer" aria-hidden="true" />
          ) : null}
          {icon !== undefined ? (
            <span className="types__icon" data-testid={iconTestId}>
              <TypeIcon iconKey={icon} />
            </span>
          ) : null}
          <span
            className="types__name"
            role={heading ? 'heading' : undefined}
            aria-level={heading?.level}
            id={heading?.id}
            aria-label={heading?.label}
            data-testid={heading?.testId}
          >
            {heading?.prefix !== undefined ? <>{heading.prefix}: </> : null}
            {to ? (
              <Link to={to} data-testid={linkTestId}>
                <bdi>{name}</bdi>
              </Link>
            ) : (
              <bdi>{name}</bdi>
            )}
            {hiddenPath ? <span className="visually-hidden">{hiddenPath}</span> : null}
          </span>
          {badges}
          {count !== undefined ? (
            <span className="types__count" data-testid={countTestId}>
              {count}
            </span>
          ) : null}
          {actions ? (
            <span className="actions actions--tight types__actions">{actions}</span>
          ) : null}
        </div>
      )}
      {children}
    </li>
  )
}
