---
paths:
  - "src/Crossfade.Web/**"
---

# Web UI

- Hand-written CSS in `wwwroot/css/app.css`, dark-first with a light theme. Every page uses the full width. A service shows in its brand color through `--provider` (`ProviderBadge`).
- Table cells are never `display: flex`; put a `<div class="row-actions">` or similar inside.
- Numbers in SVG attributes use the invariant culture.
- Write aria booleans as `"@(x ? "true" : "false")"`; Blazor drops `false` bool attributes.
- Logo: two crossfade curves over the faint bars of a level meter, a lit dot where they cross, animated by `wwwroot/js/brand-motion.js` (once on hover or load, looping while busy, still under `prefers-reduced-motion`). Below 40 px a simpler mark; `favicon.svg` is that mark with fixed colors.
- Reconnect screen (`Components/Layout/ReconnectModal.razor`, `.reconnect` in app.css): Blazor keeps `components-reconnect-show` while retrying or failed, so the CSS hides the first-attempt line then; the script calls `brandMotion.startLoops()` when it opens.
- Screenshots for the README (`docs/screenshots/`): headless Chrome in demo mode, 1440×900 at 2×, phone 390×844 at 3×.
