import test from 'node:test';
import assert from 'node:assert/strict';
import { defaultChoices, blocking, choicesPayload, outcome, submitLink, rankSuggestions, differingIds, toTemplateJson, fileName, MAX_PREFILL, MAX_PASTE, isCommunity, COMMUNITY_PREFIX, COMMUNITY_WARNING } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/templates.js';

const dep = (Entries = 1, Anchors = 0, Dates = 0, HiddenEpisodes = 0) => ({ Entries, Anchors, Dates, HiddenEpisodes });
const preview = {
  Name: 'Example Saga',
  Titles: [
    { Key: 'main', Kind: 'series', Title: 'Example Saga', Year: 2001, Ids: { Tvdb: '70001' }, Status: 'Found', Candidates: [{ ItemId: 'm1', Name: 'Example Saga' }], Dependents: dep(3, 1, 1) },
    { Key: 'film', Kind: 'movie', Title: 'The Movie', Year: 2003, Ids: { Tmdb: '20002' }, Status: 'Ambiguous', Candidates: [{ ItemId: 'f1' }, { ItemId: 'f2' }], Dependents: dep(2, 0, 1) },
    { Key: 'spin', Kind: 'series', Title: 'Origins', Year: 2010, Ids: { Tvdb: '70003' }, Status: 'Missing', Candidates: [], Dependents: dep(2, 0, 0, 1) }
  ],
  Orders: [
    { Name: 'Story order', Chronological: false, Hidden: false, Entries: 5, Ranges: 2, Anchors: 1, Groups: 1, Dates: 1, HiddenEpisodes: 1 },
    { Name: 'Release order', Chronological: true, Hidden: false, Entries: 3, Ranges: 0, Anchors: 0, Groups: 0, Dates: 1, HiddenEpisodes: 0 }
  ],
  Target: { Name: 'My Saga', Orders: ['Release order', 'Watch guide'], Entries: 14, Dates: 6, HiddenEpisodes: 3, OrdersLost: ['Watch guide'] }
};

test('found titles start chosen, ambiguous ones wait for the administrator, missing ones are kept', () => {
  const c = defaultChoices(preview);
  assert.deepEqual(c, { main: { use: 'Item', itemId: 'm1' }, film: { use: null }, spin: { use: 'Missing' } });
  assert.match(blocking(preview, c), /The Movie/);
  const chosen = { ...c, film: { use: 'Item', itemId: 'f2' } };
  assert.equal(blocking(preview, chosen), null);
  assert.deepEqual(choicesPayload(chosen), [{ Key: 'main', Use: 'Item', ItemId: 'm1' }, { Key: 'film', Use: 'Item', ItemId: 'f2' }, { Key: 'spin', Use: 'Missing' }]);
  assert.match(blocking(preview, { main: { use: 'Omit' }, film: { use: 'Omit' }, spin: { use: 'Omit' } }), /Every title is left out/);
});

test('the outcome says what is created, kept missing, left out and replaced', () => {
  const choices = { main: { use: 'Item', itemId: 'm1' }, film: { use: 'Omit' }, spin: { use: 'Missing' } };
  const text = outcome(preview, choices, 'Replace').map((l) => (l.strong || '') + l.text);
  assert.equal(text[0], 'Story order (default): 5 entries, 2 parts of seasons, 1 film or special placed between episodes, 1 group, 1 date correction, 1 hidden episode.');
  assert.equal(text[1], 'Release order (by release date): 3 entries, 1 date correction.');
  assert.match(text[2], /1 title kept as missing: Origins\. Viewers won’t see its entries until it is in your library\./);
  assert.match(text[3], /^Left out: The Movie \(removes 2 entries, 1 date correction\)\.$/);
  assert.match(text[4], /Replaced in “My Saga”: 2 viewing orders \(Release order, Watch guide\), 14 entries, 6 date corrections, 3 hidden episodes/);
  assert.equal(text[5], 'Users who chose “Watch guide” return to the default order.');
  const bare = { ...preview, Target: { ...preview.Target, Dates: 0, HiddenEpisodes: 0 } };
  assert.match(outcome(bare, choices, 'Replace')[4].text, /Watch guide\), 14 entries\. Kept:/); // no "0 date corrections"
  assert.match(outcome(preview, choices, 'Add').at(-1).text, /keeps its 2 viewing orders/);
  assert.doesNotMatch(outcome(preview, choices, 'Add')[0].text, /default/);
});

test('a short template is prefilled in the submission form, a long one is not', () => {
  const small = { format: 'franchise-organizer-template', templateVersion: 1, name: 'Saga & Co', titles: [], orders: [] };
  const link = submitLink(small);
  assert.equal(link.prefilled, true);
  const url = new URL(link.url);
  assert.equal(url.origin + url.pathname, 'https://github.com/robzombie91/jellyfin-franchise-organizer/issues/new');
  assert.equal(url.searchParams.get('template'), 'template-submission.yml');
  assert.equal(url.searchParams.get('title'), 'Template: Saga & Co');
  assert.deepEqual(JSON.parse(url.searchParams.get('template-json')), small);
  const big = { ...small, description: 'x'.repeat(MAX_PREFILL) };
  const long = submitLink(big);
  assert.equal(long.prefilled, false);
  assert.equal(new URL(long.url).searchParams.get('template-json'), null);
  assert.equal(long.gist, false); // copied and pasted into the form
  const huge = submitLink({ ...small, description: 'x'.repeat(MAX_PASTE) });
  assert.deepEqual([huge.prefilled, huge.gist], [false, true]); // too long for an issue: a gist link instead
});

test('suggestions are the same kind, ranked by title and year, and differing ids are named', () => {
  const title = { Key: 'spin', Kind: 'series', Title: 'Example Saga: Origins', Year: 2010, Ids: { Tvdb: '70003' } };
  const items = [
    { Id: 'a', Type: 'Movie', Name: 'Example Saga: Origins', ProductionYear: 2010 },
    { Id: 'b', Type: 'Series', Name: 'Unrelated Show', ProductionYear: 2010 },
    { Id: 'c', Type: 'Series', Name: 'Example Saga Origins', ProductionYear: 2011, ProviderIds: { Tvdb: '81234' } },
    { Id: 'd', Type: 'Series', Name: 'Example Saga', ProductionYear: 2001 }
  ];
  assert.deepEqual(rankSuggestions(title, items).map((i) => i.Id), ['c', 'd']);
  assert.deepEqual(differingIds(title, items[2]), ['Tvdb']);
  assert.deepEqual(differingIds(title, { ProviderIds: { tvdb: '70003', Tmdb: '5' } }), []);
});

test('the server export becomes the file format without defaults', () => {
  const server = { Format: 'franchise-organizer-template', TemplateVersion: 1, Name: 'Saga', Description: null,
    Titles: [{ Key: 'main', Kind: 'series', Title: 'Saga', Year: 2001, Ids: { Tvdb: '1' } }],
    Orders: [{ Name: 'Default', Presentation: 'grouped', Ordering: null, Hidden: false, Entries: [{ Series: 'main', SeasonNames: { '2': 'Two' }, HiddenEpisodes: [{ Season: 0, Episode: 1 }] }] }] };
  assert.deepEqual(toTemplateJson(server), {
    format: 'franchise-organizer-template', templateVersion: 1, name: 'Saga',
    titles: [{ key: 'main', kind: 'series', title: 'Saga', year: 2001, ids: { Tvdb: '1' } }],
    orders: [{ name: 'Default', presentation: 'grouped', entries: [{ series: 'main', seasonNames: { '2': 'Two' }, hiddenEpisodes: [{ season: 0, episode: 1 }] }] }]
  });
  assert.equal(fileName('Star Trek: The Next Generation (1987)'), 'star-trek-the-next-generation-1987.franchise-template.json');
  assert.equal(fileName('***'), 'franchise.franchise-template.json');
});

test('a template from the community collection is marked as community content; a file is not', () => {
  assert.equal(isCommunity(`${COMMUNITY_PREFIX}Example Saga`), true);
  assert.equal(isCommunity('example-saga.franchise-template.json'), false);
  assert.equal(isCommunity(undefined), false);
  assert.match(COMMUNITY_WARNING, /other Jellyfin users/);
});
