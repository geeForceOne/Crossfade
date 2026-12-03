// Animates the logo (Components/Shared/BrandMark.razor). Four motions, picked at random for each
// play and never the same twice in a row:
//   draw  - both curves draw themselves from the left, the dot lights up where they meet;
//   glide - the dot rides the fading-out curve down and the fading-in curve back up, like a
//           crossfader moved from one song to the other;
//   pulse - the level meter bars bounce like a playing song and the dot beats with them;
//   swap  - the curves fade into each other's place and the dot sends out a ripple.
// The sidebar and sign-in logos play one motion when hovered or focused; a mark with
// data-motion="once" plays one shortly after it appears, and one with data-motion="loop" keeps
// playing while it's on the page (pulse, the busy indicator, while syncing). Nothing moves when the
// user asks for reduced motion. A loop rests while its mark is hidden. Only the Web Animations API is used: no attribute Blazor renders
// is changed.
(() => {
    const LOOP_PAUSE = 250;
    const reduced = matchMedia("(prefers-reduced-motion: reduce)");
    const playing = new WeakSet();
    const started = new WeakSet();
    let lastMotion = null;
    const backOut = "cubic-bezier(.34,1.56,.64,1)";

    const parts = svg => {
        const q = s => [...svg.querySelectorAll(s)];
        const fill = el => { el.style.transformBox = "fill-box"; el.style.transformOrigin = "center"; return el; };
        return {
            bars: q(".bm-bar").map(fill),
            out: svg.querySelector(".bm-out"),
            in: svg.querySelector(".bm-in"),
            halo: fill(svg.querySelector(".bm-halo")),
            dot: fill(svg.querySelector(".bm-dot")),
        };
    };

    const done = anims => Promise.all(anims.map(a => a.finished.catch(() => { })));
    const drawIn = (el, opts) => {
        const len = el.getTotalLength();
        el.style.strokeDasharray = len;
        return el.animate([{ strokeDashoffset: len }, { strokeDashoffset: 0 }], { fill: "backwards", easing: "ease-in-out", ...opts });
    };
    const pop = (el, delay, duration = 420) =>
        el.animate([{ transform: "scale(0)" }, { transform: "scale(1)" }], { duration, delay, easing: backOut, fill: "backwards" });

    // Points along a path, relative to the dot's centre (32, 32), for the dot to travel.
    const along = (path, from, to, steps) => {
        const len = path.getTotalLength();
        const out = [];
        for (let i = 0; i <= steps; i++) {
            const p = path.getPointAtLength(len * (from + (to - from) * i / steps));
            out.push([p.x - 32, p.y - 32]);
        }
        return out;
    };

    const MOTIONS = {
        draw: m => done([
            drawIn(m.out, { duration: 900 }),
            drawIn(m.in, { duration: 900, delay: 80 }),
            ...m.bars.map((b, i) => b.animate([{ transform: "scaleY(0)" }, { transform: "scaleY(1)" }], { duration: 380, delay: 100 + i * 70, easing: backOut, fill: "backwards" })),
            pop(m.dot, 520, 520),
            pop(m.halo, 580, 600),
        ]),
        glide: m => {
            const path = [...along(m.out, 0, 0.5, 10), ...along(m.in, 0.5, 1, 10).slice(1), ...along(m.in, 1, 0.5, 10).slice(1)];
            const frames = path.map(([x, y], i) => ({ transform: `translate(${x}px, ${y}px)`, offset: i / (path.length - 1) }));
            return done([
                m.dot.animate(frames, { duration: 1400, easing: "ease-in-out" }),
                m.halo.animate([{ opacity: 0 }, { opacity: 0, offset: 0.85 }, { opacity: 1 }], { duration: 1400 }),
                m.out.animate([{ strokeOpacity: 1 }, { strokeOpacity: 0.35, offset: 0.5 }, { strokeOpacity: 1 }], { duration: 1400 }),
            ]);
        },
        pulse: m => done([
            ...m.bars.map((b, i) => b.animate(
                [{ transform: "scaleY(1)" }, { transform: `scaleY(${0.35 + (i % 3) * 0.25})` }, { transform: "scaleY(1.15)" }, { transform: "scaleY(0.6)" }, { transform: "scaleY(1)" }],
                { duration: 1100, delay: i * 45, easing: "ease-in-out" })),
            m.dot.animate([{ transform: "scale(1)" }, { transform: "scale(1.3)" }, { transform: "scale(1)" }, { transform: "scale(1.2)" }, { transform: "scale(1)" }], { duration: 1100, easing: "ease-in-out" }),
        ]),
        swap: m => done([
            m.out.animate([{ strokeOpacity: 1 }, { strokeOpacity: 0, offset: 0.5 }, { strokeOpacity: 1 }], { duration: 1000, easing: "ease-in-out" }),
            m.in.animate([{ strokeOpacity: 1 }, { strokeOpacity: 0.2, offset: 0.25 }, { strokeOpacity: 1, offset: 0.5 }, { strokeOpacity: 0.2, offset: 0.75 }, { strokeOpacity: 1 }], { duration: 1000, easing: "ease-in-out" }),
            m.halo.animate([{ transform: "scale(1)", opacity: 1 }, { transform: "scale(2.2)", opacity: 0 }], { duration: 800, delay: 420 }),
        ]),
    };

    const pick = () => {
        const names = Object.keys(MOTIONS).filter(n => n !== lastMotion);
        return lastMotion = names[Math.floor(Math.random() * names.length)];
    };

    async function play(svg, motion) {
        if (reduced.matches || playing.has(svg) || !svg.isConnected) return;
        playing.add(svg);
        try { await MOTIONS[motion ?? pick()](parts(svg)); }
        catch { }
        finally { playing.delete(svg); }
    }

    // Hidden marks (the reconnect dialog while it's closed) don't loop; startLoops() wakes them.
    const visible = svg => svg.checkVisibility?.() ?? true;

    async function loop(svg) {
        while (svg.isConnected && svg.dataset.motion === "loop" && !reduced.matches && visible(svg)) {
            await play(svg, "pulse");
            await new Promise(r => setTimeout(r, LOOP_PAUSE));
        }
        started.delete(svg);
    }

    function scan() {
        for (const svg of document.querySelectorAll("svg.brand-mark[data-motion]")) {
            if (started.has(svg)) continue;
            started.add(svg);
            if (svg.dataset.motion === "loop") loop(svg);
            else setTimeout(() => play(svg), 350);
        }
    }

    const trigger = e => {
        const host = e.target.closest?.(".brand, .auth-brand");
        // Only when the pointer comes in from outside, not when it moves between the logo's parts.
        if (!host || (e.relatedTarget && host.contains(e.relatedTarget))) return;
        const svg = host.querySelector("svg.brand-mark");
        if (svg) play(svg);
    };
    document.addEventListener("pointerover", trigger);
    document.addEventListener("focusin", trigger);

    // For marks that become visible without the page changing, such as an opened <dialog>.
    window.brandMotion = { startLoops: scan };

    new MutationObserver(scan).observe(document.documentElement, { childList: true, subtree: true });
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", scan); else scan();
})();
