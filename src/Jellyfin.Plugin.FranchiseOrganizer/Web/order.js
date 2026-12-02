// Where a franchise card belongs in a library listing that Jellyfin sorted by name. Pure functions, no DOM, so they can be
// tested on their own (tests/web/order.test.mjs).
//
// Jellyfin sorts by SortName, which drops leading articles ("The Promised Neverland" sits under P) and pads numbers. A listing
// is therefore rarely strictly ordered by the visible titles, so the direction is judged by a large majority of neighbouring
// pairs rather than by every pair, and the active direction (ascending or descending) is honoured.
const ARTICLES = /^(the|a|an)\s+/i;
export const keyOf = (name) => (name || '').trim().replace(ARTICLES, '').toLowerCase();
export const compare = (a, b) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true });

/** 'asc', 'desc', or null when the keys do not follow a name order (another sort, or too little to tell). */
export function detectOrder(keys) {
  let up = 0;
  let down = 0;
  for (let i = 1; i < keys.length; i++) {
    const c = compare(keys[i - 1], keys[i]);
    if (c < 0) { up++; } else if (c > 0) { down++; }
  }
  const pairs = up + down;
  if (keys.length < 2 || pairs === 0) { return null; }
  if (up / pairs >= 0.9) { return 'asc'; }
  if (down / pairs >= 0.9) { return 'desc'; }
  return null;
}

/**
 * The index among the native cards before which the franchise card goes (keys.length = after the last), or null when it
 * belongs on another page of the listing. An unrecognised order puts it first, where it is easy to find.
 * @param {string[]} keys keyOf() of the native cards, in page order
 * @param {string} name the franchise name
 * @param {{previous: boolean, next: boolean}} pages whether Jellyfin offers a previous / next page
 */
export function insertionIndex(keys, name, pages) {
  const order = detectOrder(keys);
  if (!order) { return 0; }
  const key = keyOf(name);
  const sign = order === 'asc' ? 1 : -1;
  let index = keys.findIndex((k) => compare(k, key) * sign > 0);
  if (index < 0) { index = keys.length; }
  if (index === 0 && pages.previous) { return null; }
  if (index === keys.length && pages.next) { return null; }
  return index;
}
