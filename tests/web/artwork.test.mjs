import test from 'node:test';
import assert from 'node:assert/strict';

// The artwork blob cache (Phase 9.4.1B): bounded, shared fetches, never revokes a URL the page shows, token only in a header.
let shown = [];
let made = 0; const revoked = []; const requests = [];
globalThis.ApiClient = { getUrl: (p, q) => `http://jf/${p}?v=${q.v}`, accessToken: () => 'tok' };
globalThis.fetch = async (url, opts) => { requests.push({ url, opts }); await new Promise((r) => setTimeout(r, 5)); return { ok: true, blob: async () => ({}) }; };
URL.createObjectURL = () => `blob:x/${++made}`;
URL.revokeObjectURL = (u) => revoked.push(u);
globalThis.document = { querySelectorAll: (sel) => (sel.startsWith('img') ? shown.map((u) => ({ getAttribute: () => u })) : []) };
const realNow = Date.now; let clock = 1e12; Date.now = () => clock;

const { artworkImage, sweepArtwork, artworkCacheSize } = await import('../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dom.js');

test('one fetch per image, the token in a header and never in the URL', async () => {
  const [a, b] = await Promise.all([artworkImage('f0', 'poster', 1), artworkImage('f0', 'poster', 1)]);
  assert.equal(a, b);
  assert.equal(requests.length, 1);
  assert.ok(!requests[0].url.includes('tok'));
  assert.match(requests[0].opts.headers.Authorization, /Token="tok"/);
  assert.equal(await artworkImage('f0', 'poster', 1), a); // cached
  assert.equal(requests.length, 1);
});

test('bounded: beyond 40 the oldest unshown URLs are revoked, a shown one never is', async () => {
  const first = await artworkImage('f0', 'poster', 1);
  shown = [first];                                   // still on screen
  clock += 60000;                                     // past the grace period of a URL just handed out
  for (let i = 0; i < 60; i++) { await artworkImage('f' + i, 'backdrop', 1); clock += 60000; }
  assert.ok(artworkCacheSize() <= 41, `size ${artworkCacheSize()}`);
  assert.ok(!revoked.includes(first));
  assert.ok(revoked.length >= 19);
  shown = [];
  clock += 60000;
  sweepArtwork(0);                                    // page left: everything unshown goes
  assert.equal(artworkCacheSize(), 0);
  assert.ok(revoked.includes(first));
  Date.now = realNow;
});
