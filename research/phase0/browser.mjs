// Browser smoke check: File Transformation probe and a mixed collection page.
// Usage: node browser.mjs <jellyfin-url> <boxset-id> <output-dir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';

const [base, boxSetId, outArg] = process.argv.slice(2);
await session(base, resolve(outArg), async ({ js, waitFor, shot, navigate, sleep, errors, requests }) => {
  await shot('home');
  const probe = await js(`({ ftProbe: document.documentElement.dataset.ftProbe ?? null,
    scriptTags: document.querySelectorAll('script[src*=FtProbe]').length,
    apiClient: typeof window.ApiClient, dashboard: typeof window.Dashboard, events: typeof window.Events })`);

  await navigate(`${base}/web/#/details?id=${boxSetId}`);
  await waitFor(`document.querySelectorAll('.page:not(.hide) .card').length >= 4`, 'collection cards');
  await sleep(2000);
  await shot('boxset');
  const boxset = await js(`(() => {
    const page = [...document.querySelectorAll('.itemDetailPage')].find(p => !p.classList.contains('hide'));
    return [...page.querySelectorAll('.verticalSection')].filter(s => s.offsetParent && s.querySelector('.card'))
      .map(s => ({ heading: s.querySelector('h2')?.textContent.trim(),
        cards: [...s.querySelectorAll('.card')].map(c => ({ type: c.querySelector('[data-type]')?.dataset.type ?? c.dataset.type,
          text: [...c.querySelectorAll('.cardText')].map(t => t.textContent.trim()).filter(Boolean).join(' | ') })) }));
  })()`);
  console.log(JSON.stringify({ probe, requests, boxset, errors: errors.slice(0, 10) }, null, 1));
});
