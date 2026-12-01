import { useId } from 'react'
import { useI18n } from '../i18n'
import { hasNested, type TreeType, type TypeTree } from '../lore/typeTree'
import type { TypeFold } from '../lore/useTypeFold'
import { QuietNote } from './QuietNote'
import { SearchField } from './SearchField'

/**
 * The name search over a types list that can fold, and the note when nothing matches. A flat list has nothing to find
 * among, so it draws nothing. The list under it draws `fold.shown(tree)`.
 */
export function TypeSearch({ tree, fold }: { tree: TypeTree<TreeType>; fold: TypeFold }) {
  const { t } = useI18n()
  const id = useId()
  if (!hasNested(tree)) return null
  const none = fold.searching && fold.shown(tree).length === 0
  return (
    <div className="types__search">
      <SearchField
        id={id}
        label={t('entityTypes.page.search.label')}
        value={fold.query}
        onChange={fold.setQuery}
        clearOnEscape
        testId="type-search"
      />
      {none ? (
        <QuietNote role="status" testId="type-search-none">
          {t('entityTypes.page.search.none', { term: fold.query.trim() })}
        </QuietNote>
      ) : null}
    </div>
  )
}
