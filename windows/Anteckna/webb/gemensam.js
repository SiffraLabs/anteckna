// Delar som panelen och fönstret använder: märket, personerna och ikonerna.
const IKON = {
  stopp: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="4" y="4" width="8" height="8" rx="1.5" fill="currentColor"/></svg>',
  kal: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="2.5" y="3.5" width="11" height="10" rx="2" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M2.5 6.8h11M5.5 2v3M10.5 2v3" stroke="currentColor" stroke-width="1.4" stroke-linecap="round"/></svg>',
  mik: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="5.5" y="2" width="5" height="8" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M3.5 7.5a4.5 4.5 0 009 0M8 12v2" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round"/></svg>',
  mer: '<svg viewBox="0 0 16 16" aria-hidden="true"><circle cx="3.5" cy="8" r="1.3" fill="currentColor"/><circle cx="8" cy="8" r="1.3" fill="currentColor"/><circle cx="12.5" cy="8" r="1.3" fill="currentColor"/></svg>',
  penna: '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M10.5 2.8l2.7 2.7L6 12.7l-3.3.6.6-3.3z" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linejoin="round"/></svg>',
  // Locket är en egen grupp, så att det kan lyftas när pekaren är över soptunnan.
  sop: '<svg viewBox="0 0 16 16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"><g class="lock"><path d="M2.8 4.5h10.4M6.3 4.5V2.8h3.4v1.7"/></g><path d="M4 4.5l.6 8.7h6.8l.6-8.7M6.7 7v4M9.3 7v4"/></svg>',
  kopiera: '<svg viewBox="0 0 16 16" aria-hidden="true"><rect x="5.5" y="5.5" width="8" height="8" rx="1.8" fill="none" stroke="currentColor" stroke-width="1.4"/><path d="M10.5 3.5v-.3A1.7 1.7 0 008.8 1.5H4.2a1.7 1.7 0 00-1.7 1.7v4.6a1.7 1.7 0 001.7 1.7h.3" fill="none" stroke="currentColor" stroke-width="1.4"/></svg>',
  bock: '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M3.3 8.4l3 3 6.4-6.6" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>',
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
