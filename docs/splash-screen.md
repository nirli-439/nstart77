# Startup splash screen

When you open nstart77, a short branded animation is shown while the interface loads: the
nstart77 mark fades and scales in with a soft glow, a status line tells you what is happening
("Starting...", "Loading interface...", "Loading apps, commands & shortcuts..."), and a thin
shimmer bar runs underneath. As soon as the launcher has drawn its first frame, the splash
fades out over it.

The splash never slows nstart77 down. It is only shown while nstart77 is loading anyway, and it
goes away as soon as the interface is ready. It also never blocks your typing or clicks.

## Setting it up

Open **Settings → General** (tray icon → *Settings & Themes...*, or type `settings` in the
launcher) and scroll to **Startup Splash**:

| Setting | What it does |
| --- | --- |
| **Show Splash Screen** | On (default): show the branded animation. Off: show only the plain theme background while loading, with no logo or animation. |
| **Splash Style** | **Animated** (default): icon with glow, title, status text and shimmer bar. **Minimal**: a small icon and a progress bar only. |

Changes are saved straight away and apply the next time the launcher or Settings window loads,
for example the next time nstart77 starts.

## Colours

The splash uses your current theme: background, text colour and accent, including the
**Accent Colour** override under *Look & Feel*. It also follows *Follow System Appearance*,
so you get a light splash when Windows is in light mode and a light theme is selected.
Custom themes from the Theme Studio, or ones you import as JSON, work too.

## How it works (three layers, one look)

nstart77's interface runs inside WebView2, which takes a moment to start. The splash is built
from three layers that look the same, so you see one continuous animation:

1. **Native splash (WPF).** Appears the instant the window opens, before WebView2 is
   running. It reads your theme and splash settings straight from the nstart77 database.
   This layer plays the scale-and-glow intro.
2. **HTML splash.** Built into the page (`index.html`), so it appears as soon as WebView2
   paints, before any app code has loaded. It reads a small copy of your splash settings and
   theme colours that nstart77 keeps in WebView2's local storage. That is how it matches your
   theme without asking the app first.
3. **App splash (React).** Shows while settings, apps and shortcuts are loading, then fades
   out over the finished launcher in about a quarter of a second.

All animations are simple opacity, scale and position changes. No images or videos are
loaded. Each animation stops as soon as the splash is hidden. If Windows animations are turned
off (*Settings → Accessibility → Visual effects → Animation effects*), or "reduce motion" is
on, the splash appears without moving.

## Notes

- When Windows starts nstart77 at sign-in (`--minimized`), it loads in the background and stays in the tray. In that case you won't see a splash. The launcher is ready when you first press the hotkey.
- If the interface ever has to recover (for example after a WebView2 crash), the same splash reappears with a status such as "Recovering interface...".
- The first launch after switching themes may show the previous theme's colours in the HTML layer for a fraction of a second. After that, the saved copy is up to date.
