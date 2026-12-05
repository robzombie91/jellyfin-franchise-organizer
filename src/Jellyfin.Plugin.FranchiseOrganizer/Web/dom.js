// Small DOM helpers shared by the franchise page and the dashboard editor. Text only, never innerHTML: names come from
// the library and from administrators.
export function h(tag, attrs, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v === undefined || v === null || v === false) { continue; }
    if (k === 'class') { e.className = v; } else if (k.startsWith('on')) { e.addEventListener(k.slice(2), v); } else { e.setAttribute(k, v === true ? '' : v); }
  }
  for (const kid of kids.flat()) { if (kid !== null && kid !== undefined && kid !== false) { e.append(kid.nodeType ? kid : document.createTextNode(String(kid))); } }
  return e;
}

// A Material icon (the font Jellyfin Web itself loads), always decorative: the control that holds it carries the accessible name.
export const icon = (name, extra = '') => h('span', { class: `material-icons foIc ${extra}`.trim(), 'aria-hidden': 'true' }, name);

// "1 viewing order", "2 viewing orders": the count with its correctly inflected noun.
export const plural = (n, one, many = one + 's') => `${n} ${n === 1 ? one : many}`;

// The administrator's uploaded poster or backdrop of a franchise (served only to signed-in users who can see the franchise). The request carries the user's token in
// an Authorization header, never in a URL (a URL ends up in proxy logs and browser history), and the answer is shown through a local blob URL. The version changes
// with the image content, so a replaced image is fetched anew. Resolves to a blob URL, or null if there is no such image or it cannot be fetched.
const blobs = new Map();
export async function artworkImage(franchiseId, slot, version) {
  const key = `${franchiseId}/${slot}/${version}`;
  if (blobs.has(key)) { return blobs.get(key); }
  try {
    const res = await fetch(ApiClient.getUrl(`FranchiseOrganizer/Artwork/${franchiseId}/${slot}`, { v: version }), { headers: { Authorization: `MediaBrowser Token="${ApiClient.accessToken()}"` }, referrerPolicy: 'no-referrer' });
    if (!res.ok) { return null; }
    const url = URL.createObjectURL(await res.blob());
    blobs.set(key, url);
    if (blobs.size > 40) { const oldest = blobs.keys().next().value; URL.revokeObjectURL(blobs.get(oldest)); blobs.delete(oldest); }
    return url;
  } catch { return null; }
}

// Resolves to the url if the image decodes, else null (the caller then uses the automatic artwork).
export function loads(url) {
  return url ? new Promise((resolve) => { const probe = new Image(); probe.onload = () => resolve(url); probe.onerror = () => resolve(null); probe.src = url; }) : Promise.resolve(null);
}

export function toast(text) {
  const t = h('div', { class: 'foToast', role: 'status' }, text);
  document.body.append(t);
  setTimeout(() => t.remove(), 5000);
}

// A premiere or sort date is a calendar day, not a moment: the server sends it as midnight UTC. It is written in UTC so that no time zone behind UTC shows the day before.
export function formatDay(value, locale) {
  const d = value ? new Date(value) : null;
  return d && !Number.isNaN(d.getTime()) ? d.toLocaleDateString(locale, { year: 'numeric', month: 'short', day: 'numeric', timeZone: 'UTC' }) : null;
}
