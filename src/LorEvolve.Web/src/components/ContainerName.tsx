import { chapterNumber, unchaptered } from '../stories/format'
import { useStoryLevels } from '../stories/useStoryLevels'

/**
 * Where a scene sits, drawn: "Chapter 3: The Fall", or "Unchaptered". The number is LorEvolve's and the title the
 * author's, isolated in a `<bdi>`, so a title written right to left cannot pull the number, the colon or whatever
 * follows the label into its own direction. `chapterLabel` is the same words as plain text, for where no markup can go.
 */
export function ContainerName({ chapter }: { chapter: { index: number; title: string } | null }) {
  const { levels } = useStoryLevels()
  if (chapter === null) return unchaptered(levels)
  return (
    <>
      {chapterNumber(chapter.index, levels)}: <bdi>{chapter.title}</bdi>
    </>
  )
}
