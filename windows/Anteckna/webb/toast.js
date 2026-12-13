/* toast.js, till toast.css. Korta besked som glider in efter något man gjort och går av sig själva. Ur SiffraLabs
   designsystem.

   Toast.visa(text, {typ, rubrik, tid})  typ "ok" (standard), "fel" eller "info". Returnerar beskedet.
                         tid i ms; 0 = står kvar tills man stänger. Standard 4 s, fel 7 s.
   Toast.stang(el)       stänger ett besked (samma rörelse som när tiden går ut)
   <script type="application/json" data-toast>[{"typ":"ok","text":"…"}]</script>
                         besked som ligger i sidan: visas när sidan laddats

   - Står ett modalt <dialog> öppet läggs beskedet i dialogen. Annars hamnar det bakom dialogen, och allt utanför en
     modal dialog är inert, så skärmläsaren läser det inte heller.
   - Tiden stannar medan pekaren är över beskeden, när ett av dem har fokus och när fliken är dold, och börjar om
     från början efteråt. Ett fel läses upp direkt (role="alert"), resten artigt (role="status").
   - Högst tre åt gången: det äldsta går när ett fjärde kommer. Samma text två gånger i rad ger inget nytt besked,
     den gamla börjar om.
   - Svep åt sidan eller nedåt stänger i telefonen.
   - prefers-reduced-motion: inga glidningar (toast.css), beskeden kommer och går direkt. */
(() => {
  const STD = { ok: 4000, info: 4000, fel: 7000 };
  const MAX = 3;
  const lugn = matchMedia("(prefers-reduced-motion: reduce)");
  const IKON = {
    ok: '<svg viewBox="0 0 20 20" aria-hidden="true"><circle cx="10" cy="10" r="9"/><path class="toast-bock" d="M6 10.4l2.7 2.7L14.2 7.4"/></svg>',
    fel: '<svg viewBox="0 0 20 20" aria-hidden="true"><circle cx="10" cy="10" r="9"/><path d="M10 5.6v5.3"/><circle class="toast-prick" cx="10" cy="14.2" r="1.1"/></svg>',
    info: '<svg viewBox="0 0 20 20" aria-hidden="true"><circle cx="10" cy="10" r="9"/><circle class="toast-prick" cx="10" cy="5.9" r="1.1"/><path d="M10 9v5.4"/></svg>',
  };

  // Ytan: i en öppen modal dialog, annars i body. En yta per värd.
  function yta() {
    let vard = document.body;
    for (const d of document.querySelectorAll("dialog[open]")) {
      try { if (d.matches(":modal")) vard = d; } catch { /* :modal saknas i äldre webbläsare */ }
    }
    let y = vard.querySelector(":scope > .toaster");
    if (!y) {
      y = document.createElement("section");
      y.className = "toaster";
      y.setAttribute("aria-label", "Besked");
      // Tiden stannar för hela ytan, som hos Sonner: man läser inte ett besked medan de andra går.
      const paus = pa => () => y.querySelectorAll(".toast").forEach(t => pa ? stoppa(t) : starta(t));
      y.addEventListener("pointerenter", paus(true));
      y.addEventListener("pointerleave", paus(false));
      y.addEventListener("focusin", paus(true));
      y.addEventListener("focusout", e => { if (!y.contains(e.relatedTarget)) paus(false)(); });
      vard.append(y);
    }
    return y;
  }

  const tider = new WeakMap();   // el -> {kvar, start, timer}
  function starta(el) {
    const t = tider.get(el);
    if (!t || !t.kvar || t.timer || document.hidden) return;
    t.start = performance.now();
    t.timer = setTimeout(() => stang(el), t.kvar);
  }
  function stoppa(el) {
    const t = tider.get(el);
    if (!t || !t.timer) return;
    clearTimeout(t.timer); t.timer = null;
    t.kvar = t.hel;   // börjar om: den som läste klart ska få hela tiden på sig när pekaren går
  }

  function visa(text, { typ = "ok", rubrik = "", tid } = {}) {
    if (!IKON[typ]) typ = "info";
    const y = yta();
    const sista = y.lastElementChild;
    if (sista && !sista.classList.contains("gar") && sista.dataset.text === typ + text) {
      stoppa(sista); starta(sista); return sista;
    }
    const el = document.createElement("div");
    el.className = `toast toast--${typ}`;
    el.dataset.text = typ + text;
    el.setAttribute("role", typ === "fel" ? "alert" : "status");
    el.innerHTML = `<span class="toast-ikon">${IKON[typ]}</span><div class="toast-text"></div>` +
      '<button type="button" class="toast-stang" aria-label="Stäng"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8"/></svg></button>';
    const t = el.querySelector(".toast-text");
    if (rubrik) { const r = document.createElement("strong"); r.textContent = rubrik; t.append(r); }
    const p = document.createElement("p"); p.textContent = text; t.append(p);
    el.querySelector(".toast-stang").addEventListener("click", () => stang(el));
    svep(el);
    y.append(el);
    // Det äldsta går när det blir för många
    const kvar = [...y.querySelectorAll(".toast:not(.gar)")];
    kvar.slice(0, Math.max(0, kvar.length - MAX)).forEach(stang);
    // In: en bildruta i startläget, sedan .in (toast.css har övergången)
    requestAnimationFrame(() => requestAnimationFrame(() => el.classList.add("in")));
    const hel = tid ?? STD[typ];
    tider.set(el, { kvar: hel, hel, timer: null });
    if (!y.matches(":hover, :focus-within")) starta(el);
    return el;
  }

  function stang(el) {
    if (!el || el.classList.contains("gar")) return;
    stoppa(el); tider.delete(el);
    // Fokus på stängknappen får inte försvinna med beskedet
    if (el.contains(document.activeElement)) document.activeElement.blur();
    if (lugn.matches) { el.remove(); return; }
    // Höjden från nu till noll (toast.css: .gar), så att beskeden runt glider ihop i stället för att hoppa
    el.style.height = el.offsetHeight + "px";
    el.classList.add("gar"); el.classList.remove("in");
    requestAnimationFrame(() => { el.style.height = "0px"; });
    const bort = () => el.remove();
    el.addEventListener("transitionend", e => { if (e.target === el && e.propertyName === "height") bort(); });
    setTimeout(bort, 700);   // om övergången aldrig körs (dold flik)
  }

  // Svep åt sidan eller nedåt stänger (pekskärm). Följer fingret, och släpps det före 40 px glider beskedet tillbaka.
  function svep(el) {
    let x0 = null, y0 = 0, dx = 0, dy = 0;
    el.addEventListener("pointerdown", e => {
      if (e.pointerType !== "touch" || e.target.closest("button")) return;
      x0 = e.clientX; y0 = e.clientY; dx = dy = 0;
      el.classList.add("drar");
    });
    el.addEventListener("pointermove", e => {
      if (x0 === null) return;
      dx = e.clientX - x0; dy = Math.max(0, e.clientY - y0);
      el.style.translate = Math.abs(dx) > dy ? `${dx}px 0` : `0 ${dy}px`;
    });
    const slapp = () => {
      if (x0 === null) return;
      x0 = null; el.classList.remove("drar");
      if (Math.abs(dx) > 40 || dy > 40) { el.dataset.ut = Math.abs(dx) > dy ? (dx > 0 ? "h" : "v") : "n"; el.style.translate = ""; stang(el); }
      else el.style.translate = "";
    };
    el.addEventListener("pointerup", slapp);
    el.addEventListener("pointercancel", slapp);
  }

  document.addEventListener("visibilitychange", () => {
    document.querySelectorAll(".toaster .toast:not(.gar)").forEach(t => document.hidden ? stoppa(t) : starta(t));
  });

  // Serverns besked. En kort paus så att sidan hinner komma först, som när man själv gjort något.
  const fran = () => document.querySelectorAll("script[data-toast]").forEach(s => {
    let lista = [];
    try { lista = JSON.parse(s.textContent); } catch { /* trasig json: inga besked */ }
    s.remove();
    lista.forEach((b, i) => setTimeout(() => visa(b.text, b), 240 + i * 90));
  });
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", fran); else fran();

  window.Toast = { visa, stang };
})();
