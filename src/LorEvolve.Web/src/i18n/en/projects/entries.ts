const projectsEntries = {
  searchPlaceholder: 'Search by name',
  failed: "This project's entries could not be read.",
  needsType: 'Make a type first.',
  needsTypeHint: 'An entry is of a type, so this project needs at least one.',
  canon: 'In the lore: {name}',
  import: {
    action: 'Import lore entity',
    title: 'Copy a lore entity’s values onto this entry. The lore entity is not changed.',
    eyebrow: 'From the lore',
    search: 'Find a lore entity by name',
    looking: 'Looking…',
    searchFailed: 'The lore could not be searched.',
    emptyNamed: 'No lore entity has that name.',
    emptyNone: 'The lore has no entities yet.',
    add: 'Import',
    failed: 'This lore entity could not be imported.',
    done: 'Imported from {name}: {fields}.',
    doneSkipped: 'Imported from {name}: {fields}. Not imported: {skipped}.',
    nothing:
      'Nothing was imported from {name}. Only field values that have the same name and kind as one of this entry’s fields are copied.',
    nothingSkipped:
      'Nothing was imported from {name}. Not imported: {skipped}. Only field values that have the same name and kind as one of this entry’s fields are copied.',
    changedElsewhere:
      'This entry changed after you opened it, so nothing was imported. It now shows the latest version. Try the import again if you still want it.',
    changedElsewhereStale:
      'This entry changed after you opened it, so nothing was imported. Reload the page to see the latest version, then try the import again.',
  },
}

export default projectsEntries
