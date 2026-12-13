// Mätning av panelens utskrift under en inspelning. Läggs bara in i provläget med ANTECKNA_MAT. Varje bildruta jämförs med den förra: ord som byttes i det som redan stod, rader som
// flyttade sig, rader som tonades in på nytt (animationer) och rader som inte var helt synliga. En rad som flyttar sig
// utan att listan glider är ett hopp; medan listan glider mäts farten (px per 1/60 s) som glid.
(() => {
  if (window.__matning) return;
  window.__matning = true;
  const post = m => {
    m.typ = 'mat';
    if (window.chrome?.webview) window.chrome.webview.postMessage(m);
    (window.__matlogg ||= []).push(m);
  };
  let anim = 0, animOrd = 0, ersatta = 0;
  // En rad som tonas och glider in (animationen in) räknas för sig, ett ord som tonas fram (ord) för sig.
  document.addEventListener('animationstart', ev => { if (ev.target.classList?.contains('p-rad')) anim++; else animOrd++; }, true);
  const obs = new MutationObserver(ms => {
    for (const m of ms) for (const n of m.removedNodes) if (n.nodeType === 1 && n.classList?.contains('p-rad')) ersatta++;
  });
  const ordAv = t => String(t || '').split(/\s+/).filter(Boolean);
  // Nya panelen: raden har en egen nyckel och de säkra orden i .sak. Gamla: nyckel av talare, tid och de första orden.
  function radInfo(r) {
    const p = r.querySelector('p');
    const vem = r.querySelector('b')?.textContent || '';
    const ord = ordAv(p?.textContent);
    const live = r.classList.contains('gissar');
    const nyckel = r.dataset.nyckel || (live ? 'live:' + vem : `${vem}|${r.querySelector('span')?.textContent}|${ord.slice(0, 3).join(' ')}`);
    let sakra = live ? 0 : ord.length;
    if (r.dataset.nyckel) sakra = r.querySelectorAll('p .sak').length;
    const op = parseFloat(getComputedStyle(r).opacity) * parseFloat(getComputedStyle(p || r).opacity);
    return { nyckel, vem, ord, sakra, op };
  }
  function bild() {
    const box = document.getElementById('utskrift');
    if (!box) return null;
    const topp = box.getBoundingClientRect().top;
    const ut = new Map();
    let i = 0;
    for (const r of box.querySelectorAll('.p-rad')) {
      const { nyckel, ...info } = radInfo(r);
      const b = r.getBoundingClientRect();
      ut.set(nyckel + (ut.has(nyckel) ? '#' + i : ''), { ...info, y: b.top, synlig: b.bottom > topp + 40 });
      i++;
    }
    return ut;
  }
  // Ett skiljetecken som läggs till eller tas bort på ett ord räknas för sig (tecken), inte som ett bytt ord.
  const utan = w => w.replace(/[.,?!:;]+$/, '');
  function ordAndring(o, r) {
    let exakt = 0;
    while (exakt < o.ord.length && exakt < r.ord.length && o.ord[exakt] === r.ord[exakt]) exakt++;
    let lika = exakt;
    while (lika < o.ord.length && lika < r.ord.length && utan(o.ord[lika]) === utan(r.ord[lika])) lika++;
    const djup = o.ord.length - lika;          // så många av de ord som redan stod byttes eller försvann
    const andrad = djup > 0 ? {
      vem: r.vem, djup, ord: o.ord.length,
      sakraBytta: Math.max(0, o.sakra - lika), // ord som visats som säkra och ändå byttes
      fore: o.ord.slice(Math.max(0, lika - 2)).join(' '), efter: r.ord.slice(Math.max(0, lika - 2)).join(' '),
    } : null;
    return { tecken: lika - exakt, andrad };
  }
  /** Jämför bildrutan med den förra: rader som flyttat sig (hopp, eller glid medan listan glider) och ord som byttes. */
  function jamfor(nu, forra, glider, steg) {
    const m = { andrade: [], hopp: 0, glid: 0, blink: 0, tecken: 0 };
    for (const [k, r] of nu) {
      if (r.synlig && r.op < 0.97) m.blink++;
      const o = forra.get(k);
      if (!o) continue;
      if (r.synlig && o.synlig) {
        const d = Math.abs(r.y - o.y);
        if (glider) m.glid = Math.max(m.glid, d / steg);
        else m.hopp = Math.max(m.hopp, d);
      }
      const { tecken, andrad } = ordAndring(o, r);
      m.tecken += tecken;
      if (andrad) m.andrade.push(andrad);
    }
    return m;
  }
  let forra = null, forraT = 0;
  const start = performance.now();
  function ruta() {
    const box = document.getElementById('utskrift');
    if (box && !obs.pa) { obs.observe(box, { childList: true, subtree: true }); obs.pa = true; }
    const nu = bild();
    if (nu && forra) {
      const nuT = performance.now(), steg = Math.max(1, (nuT - forraT) / (1000 / 60));
      const lista = box.querySelector('.p-lista');
      const { andrade, hopp, glid, blink, tecken } = jamfor(nu, forra, !!lista && lista.getAnimations().length > 0, steg);
      if (andrade.length || tecken || hopp > 0.5 || glid > 0.5 || blink || anim || animOrd || ersatta)
        post({ t: Math.round(nuT - start), ts: window.__start ? Math.round(nuT - window.__start) : undefined, andrade, tecken, hopp: Math.round(hopp * 10) / 10, glid: Math.round(glid * 10) / 10, ruta: Math.round(nuT - forraT), blink, anim, animOrd, ersatta, rader: nu.size });
      anim = 0; animOrd = 0; ersatta = 0;
    }
    forra = nu; forraT = performance.now();
    requestAnimationFrame(ruta);
  }
  requestAnimationFrame(ruta);
})();
