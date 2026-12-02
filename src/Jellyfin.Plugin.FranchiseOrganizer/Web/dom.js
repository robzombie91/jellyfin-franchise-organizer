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

export function toast(text) {
  const t = h('div', { class: 'foToast', role: 'status' }, text);
  document.body.append(t);
  setTimeout(() => t.remove(), 5000);
}
