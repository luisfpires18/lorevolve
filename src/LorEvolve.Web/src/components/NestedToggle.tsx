import { ChevronDown, ChevronRight } from 'lucide-react'
import { useI18n } from '../i18n'
import { Button } from './Button'

/**
 * The chevron and the count that fold the types nested under one type: the Lore catalog's cards and the types lists
 * both use it. Native button, so Enter and Space work, with `aria-expanded`. Give `name` and the label names that type
 * ("Show 2 types nested directly in Runes"); leave it out for the catalog's plain label.
 */
export function NestedToggle({
  open,
  count,
  onToggle,
  name,
  typeName,
  testId,
  className,
}: {
  open: boolean
  /** The types directly under this one. */
  count: number
  onToggle: () => void
  name?: string
  /** Only a data hook, for a caller whose label does not name the type. */
  typeName?: string
  testId: string
  /** The screen's own placement. */
  className?: string
}) {
  const { t, tn } = useI18n()
  const Chevron = open ? ChevronDown : ChevronRight
  const label =
    name === undefined
      ? tn(open ? 'lore.catalog.hideNested' : 'lore.catalog.showNested', count, { n: count })
      : tn(open ? 'entityTypes.page.hideNestedOf' : 'entityTypes.page.showNestedOf', count, {
          n: count,
          name,
        })
  return (
    <Button
      tone="text"
      size="sm"
      className={className ? `nestedtoggle ${className}` : 'nestedtoggle'}
      aria-expanded={open}
      onClick={onToggle}
      data-testid={testId}
      data-type-name={name ?? typeName}
      aria-label={label}
      title={open ? t('lore.catalog.hideNestedTitle') : t('lore.catalog.showNestedTitle')}
    >
      <Chevron aria-hidden="true" focusable="false" strokeWidth={1.75} />
      <span aria-hidden="true">{count}</span>
    </Button>
  )
}
