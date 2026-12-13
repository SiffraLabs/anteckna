// Den levande utskriften i panelen. Uppmätt före: varje gissning från talmotorn (3,5 i sekunden) byggde
// om hela utskriften och spelade inglidningen på alla rader igen, och gissningarnas ord byttes fram och tillbaka
// ("Ja." blev "Ja Ja." och sedan "Ja gärna."). Här står det som talmotorn bekräftat still och skrivs bara till,
// gissningen är det enda som får ändras, och ingen rad ritas om. Höjden glider när en rad tillkommer.
//
// Animeringen och flytet är kvar, bara hoppet i höjdled är borta. Nya ord tonas därför fram
// som förut (.24 s, samma kurva), men utan rörelse, och bara de ord som är nya.
//
// Lägen (sätts i panelens adress): prel = 'dampad' | 'samma' | 'dold' (hur gissningen visas),
// max = hur många gissade ord som visas, rull = 'glid' | 'uppifran'.
const Utskrift = (() => {
  const ordAv = t => String(t || '').split(/\s+/).filter(Boolean);
  const norm = w => w.toLowerCase().replace(/[.,?!:;]+$/, '');
  const baraTecken = (o, v) => v.startsWith(o) && /^[.,?!:;]+$/.test(v.slice(o.length));
  const SMAORD = new Set(('att och men så då det den de dem du jag vi ni han hon man är var ska kan vill har hade blir '
    + 'när om som för till på i med av från eller nu sen också inte bara ja nej').split(' '));

  /** Talmotorns gissning städad: inga skiljetecken som försvinner när orden bekräftas, inga halvhörda bokstäver
   *  ("F.", "L") och inte en gång till det ord som just bekräftats ("Ja" och gissningen "Ja."). */
  function stada(prel, sak) {
    let p = ordAv(prel);
    while (p.length && /^(?![iåö]\.$)([A-ZÅÄÖ]\.?|[a-zåäö]\.)$/.test(p[p.length - 1])) p.pop();
    p = p.map(w => w.replace(/[.?!]+$/, '')).filter(Boolean);
    const s = ordAv(sak);
    if (p.length && s.length && norm(p[0]) === norm(s[s.length - 1])) p.shift();
    // Talmotorn börjar varje gissning med stor bokstav, och när ordet bekräftas mitt i en mening blir den liten ("Det"
    // blev "det"). Vanliga småord skrivs därför små redan i gissningen; namn och annat behåller sin stora bokstav.
    if (p.length && s.length && !/[.?!]$/.test(s[s.length - 1]) && SMAORD.has(p[0].toLowerCase())) p[0] = p[0].toLowerCase();
    return p;
  }

  /** Nästa gissning, givet den som visas. Tappar talmotorn ord i början av gissningen fast de inte bekräftats
   *  ("för oss är" blev "oss är att"), står de kvar. */
  function folj(T, P) {
    for (let k = 1; k < T.length; k++) {
      const rest = T.slice(k);
      if (rest.length <= P.length && rest.every((w, i) => norm(w) === norm(P[i]))) return T.slice(0, k).concat(P);
    }
    return P;
  }

  /** En rad i utskriften: ett yttrande från en kanal. Raden skapas en gång och skrivs sedan bara till: varje ord är
   *  ett eget element, och ett ord som redan står rörs aldrig. Bara ord som är nya på sin plats tonas fram, utan
   *  rörelse i höjdled. Ett gissat ord som bekräftas oförändrat byter bara färg. */
  class Rad {
    constructor(lista, lage, m, namn, mmss, e) {
      this.lage = lage; this.sak = []; this.prel = []; this.klar = false; this.ord = [];
      this.el = document.createElement('div');
      this.el.className = 'p-rad ny gissar';
      this.el.dataset.nyckel = `${m.kanal}:${m.start}`;
      this.el.innerHTML = `<b>${e(namn)}</b><span>${mmss(m.start)}</span><p></p>`;
      this.p = this.el.querySelector('p');
      lista.appendChild(this.el);
    }
    /** Bekräftade ord läggs till i slutet; de som redan står rörs aldrig. */
    bekrafta(text) {
      const nya = ordAv(text);
      if (nya.length < this.sak.length) return;
      const tillagda = nya.slice(this.sak.length);
      if (!tillagda.length && /[.?!]$/.test(nya[nya.length - 1] || '')) {
        // Talmotorn satte punkt utan fler ord: meningen är slut och gissningen kommer inte att bekräftas.
        this.prel = [];
      } else if (tillagda.length) {
        // Gissningens första ord har nu bekräftats: de lämnar gissningen.
        this.prel = this.prel.slice(Math.min(tillagda.length, this.prel.length));
        if (this.prel.length && norm(this.prel[0]) === norm(tillagda[tillagda.length - 1])) this.prel.shift();
      }
      this.sak = nya;
      this.rita();
    }
    gissa(prel) {
      this.prel = folj(this.prel, stada(prel, this.sak.join(' ')));
      this.rita();
    }
    /** Jämför orden som ska stå med dem som står, plats för plats. Samma ord behålls (ett skiljetecken som tillkommit
     *  läggs bara till), och från första skillnaden ersätts resten av nya ord som tonas fram. */
    rita() {
      const visa = this.visa();
      let i = 0;
      while (i < Math.min(visa.length, this.ord.length) && this.behall(this.ord[i], visa[i], i)) i++;
      for (const o of this.ord.splice(i)) o.el.remove();
      for (; i < visa.length; i++) this.lagg(visa[i], i);
    }
    /** Orden som ska stå: de bekräftade och, beroende på läget, gissningens första ord. */
    visa() {
      const prel = this.lage.prel === 'dold' ? [] : this.prel.slice(0, Number(this.lage.max) || 99);
      return this.sak.map(t => ({ t, sak: true })).concat(prel.map(t => ({ t, sak: false })));
    }
    /** Står samma ord redan på platsen behålls det (ett tillkommet skiljetecken och en ny färg läggs bara på). */
    behall(o, v, i) {
      if (o.t !== v.t && !baraTecken(o.t, v.t)) return false;
      if (o.t !== v.t) { o.el.textContent = (i ? ' ' : '') + v.t; o.t = v.t; }
      if (o.sak !== v.sak) { o.el.className = v.sak ? 'sak' : 'prel'; o.sak = v.sak; }
      return true;
    }
    /** Ett nytt ord på sin plats, som tonas fram. */
    lagg(v, i) {
      const el = document.createElement('span');
      el.className = (v.sak ? 'sak' : 'prel') + ' in';
      el.textContent = (i ? ' ' : '') + v.t;
      this.p.appendChild(el);
      this.ord.push({ el, t: v.t, sak: v.sak });
    }
    /** Talmotorn är klar med yttrandet: det bekräftade är raden, gissningen tas bort. */
    avsluta(text) {
      this.prel = [];
      this.bekrafta(text);
      this.klar = true;
      this.el.classList.remove('gissar');
    }
  }

  class Lista {
    constructor(box, lage, { namn, mmss, e }) {
      this.box = box; this.lage = lage; this.namn = namn; this.mmss = mmss; this.e = e;
      this.rader = new Map();
      this.lista = document.createElement('div');
      this.lista.className = 'p-lista';
      box.classList.add('rull-' + lage.rull, 'prel-' + lage.prel);
    }
    tom() { return this.rader.size === 0; }
    visaLista() { if (this.lista.parentNode !== this.box) { this.box.textContent = ''; this.box.appendChild(this.lista); } }
    rad(m) {
      const k = `${m.kanal}:${m.start}`;
      let r = this.rader.get(k);
      if (!r) {
        this.visaLista();
        for (const o of this.rader.values()) o.el.classList.remove('ny');
        r = new Rad(this.lista, this.lage, m, this.namn(m.kanal), this.mmss, this.e);
        this.rader.set(k, r);
      }
      return r;
    }
    /** Allt som ändrar utskriften går genom ändra(), så att höjden glider i stället för att hoppa. */
    andra(f) {
      this.gallra();
      const h0 = this.lista.offsetHeight;
      f();
      for (const r of this.rader.values()) if (!r.klar) r.el.style.minHeight = r.el.offsetHeight + 'px';
      const h1 = this.lista.offsetHeight, H = this.box.clientHeight;
      if (this.lage.rull === 'uppifran' && !this.box.classList.contains('full')) {
        // Uppifrån fylls panelen nedåt och inget ovanför flyttas; först när den är full börjar raderna glida upp.
        if (h1 > H) { this.box.classList.add('full'); this.glid(h1 - H); }
        return;
      }
      if (h1 !== h0) this.glid(h1 - h0);
    }
    gissning(m) {
      this.andra(() => {
        const r = this.rad(m);
        r.bekrafta(m.sak);
        if (m.prel != null) r.gissa(m.prel);
      });
    }
    klar(m) {
      this.andra(() => {
        const r = this.rad({ kanal: m.Kanal, start: m.Start });
        r.avsluta(m.Text);
        r.el.style.minHeight = '';
      });
    }
    /** Den växande höjden tas upp med en glidning: det som redan står flyttas inte i ett ryck. */
    glid(d) {
      const ls = this.lista.style;
      const nu = new DOMMatrixReadOnly(getComputedStyle(this.lista).transform).m42 || 0;
      ls.transition = 'none';
      ls.transform = `translateY(${nu + d}px)`;
      void this.lista.offsetHeight;
      ls.transition = '';
      ls.transform = 'translateY(0)';
    }
    /** Rader långt ovanför det synliga tas bort; de syns inte, så inget flyttar sig. */
    gallra() {
      if (this.rader.size <= 40) return;
      for (const [k, r] of this.rader) {
        if (this.rader.size <= 30) break;
        if (!r.klar) continue;
        r.el.remove(); this.rader.delete(k);
      }
    }
  }
  return { Lista, stada, folj };
})();
if (typeof module !== 'undefined') module.exports = Utskrift;
