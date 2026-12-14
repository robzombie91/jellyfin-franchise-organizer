// Phase 9.2: the pure parts of drag and drop (where a drop lands, how fast the page scrolls near an edge).
import test from 'node:test';
import assert from 'node:assert/strict';
import { insertIndex, scrollSpeed, scrollHost } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dnd.js';

test('a drop lands after the rows whose middle is above the pointer', () => {
  const mids = [10, 30, 50];
  assert.equal(insertIndex(mids, 0), 0);
  assert.equal(insertIndex(mids, 20), 1);
  assert.equal(insertIndex(mids, 49), 2);
  assert.equal(insertIndex(mids, 500), 3);
  assert.equal(insertIndex([], 5), 0);
});

test('the page scrolls only near an edge, faster the closer to it, and never when away from both', () => {
  assert.equal(scrollSpeed(300, 0, 600), 0);
  assert.ok(scrollSpeed(10, 0, 600) < 0);
  assert.ok(scrollSpeed(590, 0, 600) > 0);
  assert.ok(Math.abs(scrollSpeed(2, 0, 600)) > Math.abs(scrollSpeed(40, 0, 600)));
  assert.ok(Math.abs(scrollSpeed(-50, 0, 600)) <= 18);
});

test('a touch drag scrolls the actual dashboard scroller, skipping static and non-overflowing panels', () => {
  const page = { scrollHeight: 2000, clientHeight: 620, overflowY: 'auto' };
  const shell = { parentElement: page, scrollHeight: 2000, clientHeight: 620, overflowY: 'visible' };
  const panel = { parentElement: shell, scrollHeight: 1100, clientHeight: 1100, overflowY: 'auto' };
  const list = { parentElement: panel };
  const original = globalThis.getComputedStyle;
  try {
    globalThis.getComputedStyle = (el) => el;
    assert.equal(scrollHost(list), page);
    panel.clientHeight = 400;
    assert.equal(scrollHost(list), panel);
  } finally {
    if (original) { globalThis.getComputedStyle = original; } else { delete globalThis.getComputedStyle; }
  }
});
