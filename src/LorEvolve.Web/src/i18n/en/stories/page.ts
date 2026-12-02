const storiesPage = {
  opening: 'Opening the story…',
  missing: {
    title: 'That story is not here.',
    hint: 'It may have been deleted. {link}',
    back: 'Back to the stories',
  },
  loadError: 'This story could not be opened.',
  retry: 'Try again',
  orderFailed: 'The new order could not be saved.',
  loreReordered: 'The lore of “{title}” is in a new order.',
  sceneMoved: '“{title}” is now scene {n} of {total}.',
  sceneMovedIn: '“{title}” is now scene {n} of {total} in {container}.',
  sceneMovedTo: '“{title}” moved to {container}, scene {n} of {total}.',
  sceneMoveFailed: 'That scene could not be moved.',
  chapterMoved: '“{title}” is now chapter {n} of {total}.',
  chapterNoArc: '“{title}” is now in no arc.',
  chapterMovedToArc: '“{title}” moved to {label}, last.',
  chapterMoveFailed: 'That chapter could not be moved.',
  arcMoved: '“{title}” is now arc {n} of {total}.',
  removeArc: {
    title: 'Delete {label}?',
    empty: 'It holds no chapters. The arc goes to the Trash, and you can restore it from there.',
    message:
      'Its {chapters} stay where they are, in no arc, with every scene in them. The arc goes to the Trash, and restoring it puts them back in it.',
    confirm: 'Move arc to Trash',
    busy: 'Moving…',
    failure: 'That arc could not be deleted.',
    done: 'Moved the arc “{title}” to the Trash.',
  },
  removeScene: {
    title: 'Move the scene “{title}” to the Trash?',
    message:
      'Its manuscript and saved versions go with it. The lore it links stays. You can restore it from the Trash.',
    messageWithBeats:
      'Its manuscript, saved versions and beats go with it. The lore it links stays. You can restore it from the Trash.',
    confirm: 'Move scene to Trash',
    busy: 'Moving…',
    failure: 'That scene could not be deleted.',
    done: 'Moved “{title}” to the Trash.',
  },
  removeChapter: {
    title: 'Delete {label}?',
    messageEmpty:
      'The chapter will be removed. It holds no scenes. The chapter goes to the Trash, and restoring it brings it back without moving any scene.',
    message:
      'The chapter will be removed. Its {scenes} will be moved to Unchaptered, with their manuscripts and beats. No scene is deleted. The chapter goes to the Trash, and restoring it brings it back without moving any scene.',
    confirm: 'Move chapter to Trash',
    busy: 'Moving…',
    failure: 'That chapter could not be deleted.',
    done: 'Moved the chapter “{title}” to the Trash.',
    doneOne: 'Moved the chapter “{title}” to the Trash. Its {scenes} is now in Unchaptered.',
    doneMany: 'Moved the chapter “{title}” to the Trash. Its {scenes} are now in Unchaptered.',
  },
  removeStory: {
    title: 'Move “{title}” to the Trash?',
    scenes: '{scenes}, with every manuscript',
    message:
      'Everything below goes with it. You can restore the whole story from the Trash. The lore it draws on stays.',
    confirm: 'Move story to Trash',
    busy: 'Moving…',
    failure: 'That story could not be deleted.',
  },
  newScene: 'New scene',
  newChapter: 'New chapter',
  newArc: 'New arc',
  crumb: 'Stories',
  timeline: 'View on timeline',
  views: 'Story views',
  viewStructure: 'Structure',
  viewManuscript: 'Manuscript',
  viewIdeas: 'Ideas',
  storyActions: 'Story actions for {title}',
  menuTimeline: 'View on timeline',
  suggest: 'Suggest changes',
  editStory: 'Edit story',
  deleteStory: 'Delete story',
  sent: 'Suggestion sent. It’s waiting under Review.',
  stale: 'The story could not be read again, so what is shown may be out of date.',
  staleRetry: 'Try again',
  unavailable: {
    title: 'This part of the universe is not available to you.',
    hint: 'Ideas are private to each account. The ideas in this universe belong to its owner.',
  },
  structureHeading: 'Structure',
  railLabel: 'About this story',
  asideStructured:
    'Arcs and chapters in order, and the scenes in each in the order they are told. When each happens in the world never moves it.',
  // A story without the Arc level (#658).
  asideChapters:
    'Chapters in order, and the scenes in each in the order they are told. When each happens in the world never moves it.',
  aside: 'In the order they are told. When each happens in the world never moves it.',
  empty: {
    title: 'No scenes yet.',
    hint: 'Start with a scene: the manuscript is written one scene at a time. Scenes are told in the order you set, whenever in the world each happens, and can be grouped into chapters and arcs whenever you like, or never.',
  },
  unchapteredHint: '{scenes} not in a chapter yet.',
  savedScene: 'Saved “{title}”.',
  savedChapter: 'Saved the chapter “{title}”.',
  savedArc: 'Saved the arc “{title}”.',
  fold: {
    collapse: 'Collapse',
    expand: 'Expand',
    collapseLabel: 'Collapse {label}',
    expandLabel: 'Expand {label}',
  },
}

export default storiesPage
