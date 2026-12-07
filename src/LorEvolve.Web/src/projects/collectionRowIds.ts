/**
 * The test ids of an ordered collection row (#682), as sagas and comic collections have always spelled them. A row
 * spells its own where it differs. No fold toggle here: a row with `toggle` folds.
 */
export const collectionRowIds = (prefix: string, id: string) => ({
  row: `${prefix}-${id}`,
  up: `${prefix}-${id}-up`,
  down: `${prefix}-${id}-down`,
  edit: `${prefix}-edit-${id}`,
  del: `${prefix}-delete-${id}`,
  remove: `${prefix}-remove-${id}`,
  menu: `${prefix}-actions-${id}`,
})
