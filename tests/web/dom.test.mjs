import test from 'node:test';
import assert from 'node:assert/strict';
import { BROWSE_MODES, icon, plural } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dom.js';

test('plural inflects the noun by the count (0 and 2+ plural, exactly 1 singular)', () => {
  assert.equal(plural(0, 'viewing order'), '0 viewing orders');
  assert.equal(plural(1, 'viewing order'), '1 viewing order');
  assert.equal(plural(2, 'viewing order'), '2 viewing orders');
  assert.equal(plural(1, 'member'), '1 member');
  assert.equal(plural(3, 'film', 'films'), '3 films');
  assert.equal(plural(1, 'series', 'series'), '1 series');
  assert.equal(plural(2, 'series', 'series'), '2 series');
});

// ---- L7: a premiere date is a calendar day and never shifts with the viewer's time zone
import { execFileSync } from 'node:child_process';
import { formatDay } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dom.js';

test('L7: formatDay writes the calendar day of the server value', () => {
  assert.equal(formatDay('2001-03-02T00:00:00.0000000Z', 'en-US'), 'Mar 2, 2001');
  assert.equal(formatDay('2001-12-31T00:00:00Z', 'en-US'), 'Dec 31, 2001');
  assert.equal(formatDay(null), null);
  assert.equal(formatDay('not a date'), null);
});

test('L7: the same day in time zones behind and ahead of UTC (the old local-time formatting shifted by a day behind it)', () => {
  const script = `import { formatDay } from ${JSON.stringify(new URL('../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dom.js', import.meta.url).href)};
    console.log(formatDay('2001-03-02T00:00:00Z', 'en-US') + '|' + new Date('2001-03-02T00:00:00Z').toLocaleDateString('en-US', { year: 'numeric', month: 'short', day: 'numeric' }));`;
  const run = (tz) => execFileSync(process.execPath, ['--input-type=module', '-e', script], { env: { ...process.env, TZ: tz } }).toString().trim().split('|');
  for (const tz of ['America/Los_Angeles', 'America/New_York', 'UTC', 'Europe/Berlin', 'Pacific/Auckland']) { assert.equal(run(tz)[0], 'Mar 2, 2001', tz); }
  assert.equal(run('America/Los_Angeles')[1], 'Mar 1, 2001');   // the pre-fix rendering, for the record
});

test('browsing labels retain the saved mode keys and display order', () => {
  assert.deepEqual(BROWSE_MODES, [
    ['flat', 'Seasons'], ['grouped', 'Shows'], ['manual', 'Viewing Order'], ['chronological', 'Release Order']
  ]);
});

test('phone controls use accessible decorative SVGs even without the client icon font', () => {
  const previous = globalThis.document;
  globalThis.document = {
    createElementNS(ns, tag) {
      assert.equal(ns, 'http://www.w3.org/2000/svg');
      return { tag, attrs: {}, setAttribute(k, v) { this.attrs[k] = v; }, append(child) { this.child = child; } };
    }
  };
  try {
    const names = ['play_arrow', 'check', 'view_list', 'grid_view', 'expand_more', 'expand_less', 'vertical_align_top',
      'skip_next', 'menu', 'drag_indicator', 'delete', 'edit', 'undo', 'redo', 'visibility', 'visibility_off', 'help_outline'];
    const paths = names.map((name) => {
      const svg = icon(name);
      assert.equal(svg.tag, 'svg');
      assert.equal(svg.attrs['aria-hidden'], 'true');
      assert.equal(svg.attrs.focusable, 'false');
      assert.equal(svg.child.tag, 'path');
      assert.ok(svg.child.attrs.d);
      return svg.child.attrs.d;
    });
    assert.equal(new Set(paths).size, names.length);
  } finally {
    if (previous) { globalThis.document = previous; } else { delete globalThis.document; }
  }
});
