// Pure helpers of the inline episode browser (no DOM, no network): what the season selector lists, how an entry is named, which one opens first, and what
// is remembered across a visit to the player. Unit-tested in tests/web/seasons.test.mjs.

const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();

// One selectable entry of the flat presentation: a season, or a standalone item (movie, special, OVA...) at the position the view gives it.
export const entryKey = (s) => `${dash(s.NodeId)}:${s.SeasonNumber ?? ''}`;
export const isSeason = (s) => s.Kind === 'Season' || s.Kind === 'Series';
export const isStandalone = (s) => s.Kind === 'Item';

// How many distinct series the seasons come from: with more than one, seasons are named "Series · Season N" because season numbers repeat.
export function seriesCount(sections) {
  return new Set(sections.filter(isSeason).map((s) => s.Item?.SeriesName || s.Item?.Name || dash(s.NodeId))).size;
}

// The label of a section: the administrator's override, else Jellyfin's name; numbered by its season number only when there is no name at all (an unnumbered
// season keeps its own name; a year-numbered season such as 2005 is just "Season 2005"). Standalone items carry their own title.
export function entryLabel(s, multiSeries) {
  const name = (s.Name || s.Item?.Name || '').trim();
  const base = name || (s.Number != null ? (s.Number === 0 ? 'Specials' : `Season ${s.Number}`) : 'Unnumbered season');
  const series = s.Item?.SeriesName;
  if (multiSeries && s.Kind === 'Season' && series && !base.toLowerCase().includes(series.toLowerCase())) { return `${series} · ${base}`; }
  return base;
}

// Short second line for a standalone entry in the selector.
export const CATEGORY = { Movie: 'Movie', Special: 'Special', Ova: 'OVA', Short: 'Short', Featurette: 'Featurette', Other: 'Other' };

// Which entry opens first: the one remembered for this franchise (coming back from the player), else the one holding the user's Next Up entry, else the first
// season with something unwatched, else the first entry.
export function chooseDefault(entries, next, savedKey) {
  if (!entries.length) { return null; }
  if (savedKey && entries.some((s) => entryKey(s) === savedKey)) { return savedKey; }
  if (next) {
    const hit = entries.find((s) => dash(s.NodeId) === dash(next.NodeId) && (s.SeasonNumber ?? null) === (next.SeasonNumber ?? null))
      || entries.find((s) => dash(s.NodeId) === dash(next.NodeId));
    if (hit) { return entryKey(hit); }
  }
  const unwatched = entries.find((s) => isSeason(s) && (s.Item?.UserData?.UnplayedItemCount ?? 0) > 0)
    || entries.find((s) => isStandalone(s) && s.Item && s.Item.UserData?.Played !== true);
  return entryKey(unwatched || entries[0]);
}

// What is kept between visits (sessionStorage, per franchise and view): the selected entry, the row's scroll position and the page's.
export const stateKey = (franchiseId, viewId) => `foPage:${dash(franchiseId)}:${dash(viewId)}`;
export function readState(storage, franchiseId, viewId) {
  try {
    const v = JSON.parse(storage.getItem(stateKey(franchiseId, viewId)) || 'null');
    return v && typeof v === 'object' ? { key: typeof v.key === 'string' ? v.key : null, left: Number(v.left) || 0, top: Number(v.top) || 0 } : null;
  } catch { return null; }
}
export function writeState(storage, franchiseId, viewId, value) {
  try { storage.setItem(stateKey(franchiseId, viewId), JSON.stringify({ key: value.key ?? null, left: Math.max(0, Math.round(value.left || 0)), top: Math.max(0, Math.round(value.top || 0)) })); } catch { /* storage unavailable: nothing is remembered */ }
}

// "S1:E3" / "S2005:E12" / "E3" / "" for an episode; movies and specials are never numbered as episodes.
export function episodeNumber(item) {
  if (!item || item.Type !== 'Episode') { return ''; }
  const e = item.IndexNumber != null ? `E${item.IndexNumber}${item.IndexNumberEnd && item.IndexNumberEnd !== item.IndexNumber ? '–' + item.IndexNumberEnd : ''}` : '';
  const s = item.ParentIndexNumber != null ? `S${item.ParentIndexNumber}` : '';
  return s && e ? `${s}:${e}` : s || e;
}

export const TICKS = 10000000;
export const runtime = (item) => (item?.RunTimeTicks && item.RunTimeTicks >= 30 * TICKS ? Math.max(1, Math.round(item.RunTimeTicks / TICKS / 60)) : null);
export function progressPercent(item) {
  const ud = item?.UserData;
  if (!ud || ud.Played || !ud.PlaybackPositionTicks || !item.RunTimeTicks) { return null; }
  return Math.min(100, Math.round((ud.PlaybackPositionTicks / item.RunTimeTicks) * 100));
}
