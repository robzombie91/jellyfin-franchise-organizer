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

// "1 viewing order", "2 viewing orders": the count with its correctly inflected noun.
export const plural = (n, one, many = one + 's') => `${n} ${n === 1 ? one : many}`;

// The administrator's uploaded poster or backdrop of a franchise (served only to signed-in users who can see the franchise). The version changes with the
// image content, so a replaced image is fetched anew; the user's own token is appended the way Jellyfin Web does for streams, because an image request
// cannot carry an Authorization header.
export function artworkUrl(franchiseId, slot, version) {
  return ApiClient.getUrl(`FranchiseOrganizer/Artwork/${franchiseId}/${slot}`, { v: version, ApiKey: ApiClient.accessToken() });
}

// Resolves to the url if the image loads, else null (the caller then uses the automatic artwork).
export function loads(url) {
  return url ? new Promise((resolve) => { const probe = new Image(); probe.onload = () => resolve(url); probe.onerror = () => resolve(null); probe.src = url; }) : Promise.resolve(null);
}

export function toast(text) {
  const t = h('div', { class: 'foToast', role: 'status' }, text);
  document.body.append(t);
  setTimeout(() => t.remove(), 5000);
}
