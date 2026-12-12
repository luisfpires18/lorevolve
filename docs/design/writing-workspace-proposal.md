# Writing workspace: design proposal and evidence (#599)

Parent Issue #599, plan PR #654, children #655 (PR #659), #656 (PR #660), #657 (PR #661) and #658 (this record).
Owner rule "Keep PROD design": the same layout and components as PROD. No alternative layout, no mock, no table view,
no input placeholders. A fix that would need a new layout is listed as an owner decision, not built.

Evidence lives on the draft release `evidence-599-writing-workspace`
(https://github.com/luisfpires18/lorevolve/releases/tag/evidence-599-writing-workspace). "Before" files are
`before-<scenario>-<width>.png`, captured at `715a2963` before C1 (manifest: in git history, `docs/design/evidence/599-before-manifest.json`).
"After" files are `after-<scenario>-<width>.png`, captured at the C4 head; the PR for #658 lists each with its
SHA-256, commit and viewport. Widths are 1440 and 390. All are full-page captures of a local stack with a fresh
database.

## 1. Captured workspace

| Scenario                     | What it shows                                                                    | Before | After |
| ---------------------------- | -------------------------------------------------------------------------------- | ------ | ----- |
| `story-default-folded`       | A story with an empty arc, two chapters and three scenes, folded                 | yes    | yes   |
| `story-scene-beats-open`     | The same story with a scene and its beats open                                   | yes    | yes   |
| `story-empty`                | A story with nothing in it                                                       | yes    | yes   |
| `story-reader`               | The default story for a Viewer                                                   | yes    | yes   |
| `film-outline-renamed-level` | A Film outline; after C1 its Act level reads "Movement"                          | yes    | yes   |
| `film-node-drawer`           | A Film node open in its drawer                                                   | yes    | yes   |
| `story-speech-level`         | A story with a Speech level after Beat and two Speech nodes under a beat (new)   | no     | yes   |
| `story-node-drawer`          | A Speech node open in its drawer, with its `where` line (new)                    | no     | yes   |
| `story-renamed`              | Scene renamed "Sequence" and Chapter renamed "Part" (new)                        | no     | yes   |
| `story-no-arc`               | A story whose Arc level was removed: chapters are the root list (new)            | no     | yes   |

"New" screens did not exist before C2 and C3, so they have no before file. C3 also left `657-*.png` on the release,
taken at `50d1d4de`, before its last fixes; the `after-*` files replace them as the record.

## 2. Observed problems

1. **The Levels view chip said "Manuscript".** A story's view chips gave every view other than Structure the
   Manuscript word, so the Levels view (#647) read "Manuscript" twice in the bar. Seen in every before story capture.
2. **A beat's nodes did not line up.** Each beat is one inline fact: its name and its value on one line. With nodes,
   each beat's rows and Add button started after its own name, so "Arrival" and "Departure" put their Add buttons at
   different edges, and at 390 the rows lost their indent. Seen in the C2 captures and the first C4 run.
3. **A story without Arc still said "Arcs and chapters in order".** The note above the structure kept the Arc word
   after the Arc level was removed.
4. **The structure note and the New buttons wrapped by chance.** They shared one row, so whether New scene sat beside
   the other buttons or alone on a second line depended on the page width and on whether the story has a premise in
   the rail. `before-story-scene-beats-open-1440` (premise) and `657-default-1440` (no premise) differ for that
   reason only.

## 3. The fix per problem

| Problem | Fix                                                                                                                                                                               | Files                                                                           | Evidence                                                    |
| ------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------- | ----------------------------------------------------------- |
| 1       | The Levels chip takes the project's own section word (`projectSectionLabel`), as the Film and Comic bars do. Structure and Manuscript keep the story words.                        | `components/stories/StoryBar.tsx`                                               | any `before-story-*` and `after-story-*`; spec below        |
| 2       | `BeatNodes` wraps its rows and buttons in `.beatnodes`; that value takes the row's full width under the beat name. A story without custom levels draws nothing new.       | `components/stories/BeatNodes.tsx`, `styles/067-stories.css`                     | `after-story-speech-level-1440`, `-390`                     |
| 3       | A story with chapters but no Arc level reads "Chapters in order, and the scenes in each..." (en and pt-PT).                                                                       | `components/stories/StoryScenes.tsx`, `i18n/*/stories/page.ts`                  | `after-story-no-arc-1440`, `-390`; spec below               |
| 4       | The note is its own line (`QuietNote spacing="hint"`), and the New buttons sit together in one `actions` row under it, at every width, as PROD looks with a premise.             | `components/stories/StoryScenes.tsx`                                            | `before-story-scene-beats-open-1440` and `after-story-*-1440` |

Specs: `story-levels-words.spec.ts` asserts the Levels chip text, the default "Editing a scene" eyebrow and the no-Arc
note. Paths are under `src/LorEvolve.Web/src/` and `tests/LorEvolve.E2E/specs/`.

## 4. Slice 3 checklist (plan PR #654)

| Item                                                                 | Answer                                                                                                                                       |
| -------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- |
| (a) Toolbar buttons and note wrapping at 390 and 1440                | Fixed: problem 4.                                                                                                                            |
| (b) Row heading, count, badge and action alignment on every row      | Arc, chapter and scene rows are one `TypeRow` and already line up. Node rows: fixed by problem 2.                                           |
| (c) Nested rows inside a folded beat keep indent, no sideways scroll | Fixed by problem 2. Every 390 capture is 390 px wide, and `story-levels-words.spec.ts` checks no sideways scroll at 390.                     |
| (d) Empty, no-Arc and read-only states                               | Empty and reader already fine (`after-story-empty`, `after-story-reader`). No-Arc words: fixed by problem 3.                                |
| (e) Button size and tone follow `NewButton`                          | Already fine: New scene is primary, New arc, New chapter, Add scene and Add Speech are secondary.                                           |
| (f) Focus order and aria labels name the row                         | Already fine by code reading: rows, folds and menus carry the row's name (C2 and C3 specs assert the labels). Not audited with a reader.     |

## 5. Owner decisions (not built)

- An open scene draws its actions under its title, a folded one beside it (`TypeRow`, as on PROD). Making them equal
  needs a layout change.
- In a full-page capture at 390 the floating New scene button and the Feedback button show mid-page. That is how a
  fixed control is captured, not a layout fault. The "Skip to main content" label in the before files is a focus
  left by that capture run.

## 6. Checklist against #599

| #599 item                                                                                                            | Covered by                                                                                                                                                                         |
| -------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| In scope: capture current workspace; design proposal and screenshot evidence                                         | This file; `before-*` and `after-*` on the release                                                                                                                               |
| In scope: reuse navigation, editor, cards, dialogs, status and empty states; responsive hierarchy, contextual actions | `OutlineBranch`, `NodeEditor`, `TypeRow`, `EmptyState`, `LoadError` reused (C2, C3); `after-story-speech-level`, `after-story-node-drawer`, `-390` files                          |
| In scope: preserve manuscript and story operations; split into child issues                                         | No route, API or manuscript change; children #655 to #658; existing `story-*.spec.ts` and `manuscript*.spec.ts` unchanged                                                         |
| AC: existing writing content and manuscript workflows remain available                                               | `after-story-default-folded`, `after-story-scene-beats-open`; unchanged `story-workspace`, `manuscript` specs                                                                    |
| AC: default hierarchy renders correctly; custom Speech yields Add Speech on Beat                                     | `after-story-default-folded`, `after-story-speech-level`; `story-levels.spec.ts` (default story, Add Speech, node drawer, reader, refresh, beat holds nodes)                       |
| AC: removing Act updates the root; rename propagates to labels and actions                                           | `after-story-no-arc`, `after-story-renamed`, `after-film-outline-renamed-level`; `story-levels-words.spec.ts`, `project-levels.spec.ts` (Act renamed "Movement")                  |
| AC: design evidence on desktop and mobile; focused E2E for hierarchy navigation and creation                         | Every scenario at 1440 and 390; `story-levels.spec.ts` and `story-levels-words.spec.ts` (written; CI runs them at milestone close-out, PR #624)                                   |

## 7. Words that do not follow a rename yet

Out of scope for #599 and left for the owner to judge on DEV: the Manuscript view's header counts ("1 chapter" there,
"Part: 1" on Structure), the Script page, comic collections, search, the timeline, announcements to screen readers,
and the scene, chapter and arc delete confirms. They keep the built-in words.
