// Delar som panelen och fönstret använder: märket, personerna och ikonerna.
const IKON = {
  stopp: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="4" y="4" width="8" height="8" rx="1.5" fill="currentColor"/></svg>',
  kal: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="2.5" y="3.5" width="11" height="10" rx="2" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M2.5 6.8h11M5.5 2v3M10.5 2v3" stroke="currentColor" stroke-width="1.4" stroke-linecap="round"/></svg>',
  mik: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="5.5" y="2" width="5" height="8" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M3.5 7.5a4.5 4.5 0 009 0M8 12v2" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round"/></svg>',
  hogt: '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M3 6h2.5L9 3v10L5.5 10H3z" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linejoin="round"/><path d="M11.2 5.5a3.5 3.5 0 010 5" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round"/></svg>',
};
const e = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const ruta = (px, klass = '') => px < 48
  ? `<span class="ruta liten ${klass}" style="--t:${px}px"><span class="t-ram"><span class="t-sym">An</span></span></span>`
  : `<span class="ruta ${klass}" style="--t:${px}px"><span class="t-ram"><span class="t-nr">02</span><span class="t-sym">An</span><span class="t-namn">Anteckna</span></span></span>`;
const initial = n => (String(n || '?').trim()[0] || '?').toUpperCase();
const avatar = (namn, plats) => `<span class="av p${plats}" title="${e(namn)}">${e(initial(namn))}</span>`;
const kbd = '<kbd>Ctrl</kbd><kbd>Alt</kbd><kbd>A</kbd>';
const mmss = s => { s = Math.max(0, Math.floor(s)); return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; };
const skicka = m => window.chrome?.webview?.postMessage(m);
const lyssna = f => window.chrome?.webview?.addEventListener('message', ev => f(ev.data));
