import { useI18n } from '../../i18n'
import { Button } from '../Button'
import { Callout } from '../Callout'

/**
 * A save the server refused because content sits in the levels it would drop or no longer allow: each level and its
 * count, a line saying nothing was saved or lost, and the way to the Structure view where the author moves or deletes
 * that content. The page keeps the draft; the server never moves or deletes content on its own.
 */
export function LevelsConflict({
  levels,
  nameOfKey,
  structureHref,
}: {
  levels: readonly { key: string; nodes: number }[]
  nameOfKey: (key: string) => string
  structureHref: string
}) {
  const { t, tn } = useI18n()
  return (
    <Callout
      look="callout"
      tone="warning"
      role="alert"
      title={t('projects.levels.conflictTitle')}
      testId="levels-conflict"
      actions={
        <Button tone="secondary" to={structureHref} data-testid="levels-open-structure">
          {t('projects.levels.openStructure')}
        </Button>
      }
    >
      <ul className="plainlist">
        {levels.map((level) => (
          <li key={level.key} data-testid={`levels-conflict-${level.key}`}>
            {t('projects.levels.conflictLine', {
              level: nameOfKey(level.key),
              items: tn('projects.levels.conflictItems', level.nodes),
            })}
          </li>
        ))}
      </ul>
      <p>{t('projects.levels.conflictText')}</p>
    </Callout>
  )
}
