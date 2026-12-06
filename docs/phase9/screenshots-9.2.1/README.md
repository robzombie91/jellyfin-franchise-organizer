# Phase 9.2.1 screenshots (0.6.1.0 development build)

Captured in the isolated Docker instance (synthetic media, the Phase 7.4 Pokémon library, Firefox through WebDriver BiDi) by `research/phase0/phase921.mjs`, `light921.mjs` and `perf921.mjs`.
`dark` is Jellyfin's real Dark theme, `light` its real Light theme (switched through the display-preferences page and restored afterwards). Mobile images were taken from a fresh page load at
390 x 844, tablet at 820 wide. Alpha Beta is the mixed fixture (two series with overlapping season numbers, specials, two films; some episodes watched, one at 40 %).

| Subject | Files |
|---|---|
| Seasons, Grid (the card row) and List | `seasons-grid-dark/light.png`, `seasons-list-dark/light.png` |
| By series with its inline browser (series selector, then that series' seasons) | `by-series-grid-dark/light.png`, `by-series-list-dark/light.png` |
| Timeline, List and Grid | `timeline-list-dark/light.png`, `timeline-grid-dark/light.png` |
| Chronological, List and Grid | `chronological-list-dark/light.png`, `chronological-grid-dark/light.png` |
| Pokémon (1,297 entries; only the first page is drawn) | `pokemon-timeline-grid-dark.png`, `pokemon-by-series-dark.png`, `pokemon-seasons-dark.png` |
| Movie-only franchise (Solo Films) and year-numbered seasons | `movie-only-by-series-dark.png`, `movie-only-timeline-grid-dark.png`, `year-franchise-by-series-dark.png` |
| **Play button, before (0.6.0.0) and after (0.6.1.0)** | `play-before-timeline-0.6.0.0.png` / `play-after-timeline-0.6.1.0.png`, `play-before-inline-0.6.0.0.png` / `play-after-inline-0.6.1.0.png`, `play-before-timeline-mobile-0.6.0.0.png` / `play-after-timeline-mobile-0.6.1.0.png` |
| Watched and partly watched entries | the green check is on watched cards in every Alpha Beta image; the blue progress bar is on `S1:E2 · Beta 1x2` (40 %), e.g. `timeline-grid-light.png`; marks and Play never overlap (asserted in the test) |
| Tablet (820 px) | `tablet-seasons-grid-dark.png`, `tablet-timeline-list-dark.png`, `tablet-timeline-grid-dark.png` |
| Mobile (390 px, fresh load) | `mobile-seasons-grid-dark.png`, `mobile-seasons-list-dark.png`, `mobile-timeline-list-dark.png`, `mobile-timeline-grid-dark.png`, `mobile-timeline-grid-light.png`, `mobile-by-series-list-dark/light.png` |

Notes: pages are captured as the app had scrolled them (the franchise page scrolls inside its own container), so some images start below the hero. The Play control is the same in list rows, grid
cards and inline cards: a 44 x 44 px target with a 32 px chip in the theme's own colours and a 22 px `play_arrow`.
