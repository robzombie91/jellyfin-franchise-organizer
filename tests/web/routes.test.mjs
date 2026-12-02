// BUG-002 regression: run with `node --test tests/web/`. A small fake window that behaves like a browser's: pushState and
// replaceState change the address silently; hashchange/popstate fire only for hash writes and Back/Forward.
import test from 'node:test';
import assert from 'node:assert/strict';
import { watchRoutes } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/routes.js';

function fakeWindow(start = 'http://x/web/#/home') {
  const listeners = {};
  const stack = [start];
  let at = 0;
  const win = {
    listeners,
    location: { get href() { return stack[at]; } },
    addEventListener: (t, f) => { (listeners[t] ??= []).push(f); },
    fire: (t) => (listeners[t] || []).forEach((f) => f()),
    history: {
      pushState(_s, _t, url) { stack.splice(at + 1); stack.push('http://x/web/' + url); at++; return 'pushed'; },
      replaceState(_s, _t, url) { stack[at] = 'http://x/web/' + url; },
    },
    back() { at--; win.fire('popstate'); },
    forward() { at++; win.fire('popstate'); },
    setHash(h) { stack.splice(at + 1); stack.push('http://x/web/' + h); at++; win.fire('popstate'); win.fire('hashchange'); },
  };
  return win;
}

test('BUG-002 reproduced: with hashchange/popstate alone, router navigation (pushState) is invisible', () => {
  const win = fakeWindow();
  let seen = 0;
  win.addEventListener('hashchange', () => seen++);
  win.addEventListener('popstate', () => seen++);
  win.history.pushState(null, '', '#/home.html');
  assert.equal(seen, 0, 'the overlay would stay: nothing tells the plugin the route changed');
});

test('pushState and replaceState (Jellyfin router) notify, and keep their behaviour', () => {
  const win = fakeWindow();
  const hashes = [];
  watchRoutes(win, () => hashes.push(new URL(win.location.href).hash));
  assert.equal(win.history.pushState(null, '', '#/franchise?id=1'), 'pushed');
  win.history.pushState(null, '', '#/home');
  win.history.pushState(null, '', '#/search');
  win.history.replaceState(null, '', '#/movies?topParentId=2');
  win.history.pushState(null, '', '#/dashboard');
  win.history.pushState(null, '', '#/details?id=abc');
  assert.deepEqual(hashes, ['#/franchise?id=1', '#/home', '#/search', '#/movies?topParentId=2', '#/dashboard', '#/details?id=abc']);
});

test('one notification per change even when several events fire; Back/Forward notify', () => {
  const win = fakeWindow();
  let n = 0;
  watchRoutes(win, () => n++);
  win.setHash('#/franchise?id=1'); // popstate + hashchange
  assert.equal(n, 1);
  win.history.pushState(null, '', '#/home');
  assert.equal(n, 2);
  win.back();
  assert.equal(n, 3);
  win.forward();
  assert.equal(n, 4);
  win.history.replaceState(null, '', '#/home'); // same address: nothing changed
  assert.equal(n, 4);
});

test('a failing handler never breaks Jellyfin\'s navigation', () => {
  const win = fakeWindow();
  watchRoutes(win, () => { throw new Error('boom'); });
  const warn = console.warn; console.warn = () => {};
  try { assert.equal(win.history.pushState(null, '', '#/x'), 'pushed'); } finally { console.warn = warn; }
});
