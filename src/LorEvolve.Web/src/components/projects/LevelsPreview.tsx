import { useI18n } from '../../i18n'
import { hasLevelChanges, type LevelChanges, type LevelRow } from '../../projectEntities/levelRows'
import { levelWordOf } from '../../projectEntities/useLevelsEditor'
import { QuietNote } from '../QuietNote'
import { DrawerSection } from '../Section'

/** What a save would change, by level name, and the order that results, before anything is saved. */
export function LevelsPreview({
  changes,
  rows,
}: {
  changes: LevelChanges
  rows: readonly LevelRow[]
}) {
  const { t } = useI18n()
  const lines = [
    changes.added.length > 0 && t('projects.levels.added', { names: changes.added.join(', ') }),
    changes.removed.length > 0 &&
      t('projects.levels.removed', { names: changes.removed.join(', ') }),
    ...changes.renamed.map(({ from, to }) => t('projects.levels.renamed', { from, to })),
    changes.skippable.length > 0 &&
      t('projects.levels.skippableChanged', { names: changes.skippable.join(', ') }),
    changes.reordered && t('projects.levels.reordered'),
  ].filter((line): line is string => typeof line === 'string')

  return (
    <DrawerSection
      title={t('projects.levels.changesTitle')}
      titleId="levels-changes"
      testId="levels-changes"
    >
      {hasLevelChanges(changes) ? (
        <>
          <ul className="plainlist stack stack--2">
            {lines.map((line) => (
              <li key={line}>{line}</li>
            ))}
          </ul>
          <QuietNote spacing="hint">
            {t('projects.levels.newOrder', {
              names: rows.map((row) => row.label.trim() || levelWordOf(row.key)).join(', '),
            })}
          </QuietNote>
        </>
      ) : (
        <QuietNote spacing="hint">{t('projects.levels.noChanges')}</QuietNote>
      )}
    </DrawerSection>
  )
}
