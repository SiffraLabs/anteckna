"""Anteckningarna efter ett samtal i Anteckna: titel, översikt, vem gör vad, beslut och datum ur utskriften, med en
språkmodell som körs i din egen dator. Inget lämnar datorn.

Anteckna sparar varje samtal i %LOCALAPPDATA%\\Anteckna\\samtal\\<id>\\ (samtal.json, mik.wav, ljud.wav). Det här
skriptet skriver anteckningar.json bredvid, och fönstret i Anteckna visar den. Medan det arbetar ligger filen `arbetar`
i mappen, så att fönstret säger det.

Modellen: en llama.cpp-server (llama-server) eller annan server med samma gränssnitt som OpenAI:s chat completions och
stöd för JSON-schema, på den egna datorn. Adressen tas ur miljövariabeln ANTECKNA_MODELL (standard
http://127.0.0.1:8080). Skriptet startar ingen server själv.

Talarna: hörs två röster i samma kanal (högtalartelefonen i mikrofonen, flera i ett möte) delas kanalen med
talaruppdelningen (talare.py, sherpa-onnx i processorn) innan modellen läser, om sherpa-onnx och modellerna finns (se
hamta_modeller.py). I mikrofonen är den starkaste rösten den som sitter vid datorn; de andra heter Andra, Andra 2 och så
vidare tills modellen hört deras namn.

Skriptet skriver bara ut tal och tider, aldrig vad som sades.

  python efter.py <mapp> [<mapp> ...]   samtalen i mapparna (det knappen Gör dem nu i Anteckna kör)
  python efter.py alla                  alla stoppade samtal som saknar anteckningar
  python efter.py status                hur många samtal som har anteckningar
"""
import json
import os
import sys
import time
import urllib.request
from datetime import datetime
from pathlib import Path

HAR = Path(__file__).resolve().parent
ROT = Path(os.environ.get("ANTECKNA_SAMTAL") or Path(os.environ.get("LOCALAPPDATA", Path.home())) / "Anteckna" / "samtal")
MODELL = os.environ.get("ANTECKNA_MODELL", "http://127.0.0.1:8080").rstrip("/")
DAGAR = ["måndag", "tisdag", "onsdag", "torsdag", "fredag", "lördag", "söndag"]
MAN = ["januari", "februari", "mars", "april", "maj", "juni", "juli", "augusti", "september", "oktober", "november", "december"]


def _lista(falt):
    return {"type": "array", "items": {"type": "object", "properties": {f: {"type": "string"} for f in falt},
                                       "required": list(falt)}}


SCHEMA = {
    "type": "object",
    "properties": {"titel": {"type": "string"}, "oversikt": {"type": "string"}, "gora": _lista(("vem", "text", "datum")),
                   "beslut": _lista(("text", "tid")), "datum": _lista(("datum", "text")), "namn": _lista(("talare", "namn"))},
    "required": ["titel", "oversikt", "gora", "beslut", "datum", "namn"],
}

INSTRUKTION = """Du skriver anteckningar efter ett samtal, på svenska, åt {namn}. Utskriften är gjord av en talmotor och kan ha fel i enstaka ord.
Svara med JSON enligt schemat:
- titel: vad samtalet handlade om, högst sju ord, utan datum. Till exempel "Nya sajten med Norrbacka Fastigheter".
- oversikt: två till fyra meningar om vad samtalet gällde och vad som bestämdes, i förfluten tid, med namnen.
- gora: varje sak någon lovade eller fick i uppdrag att göra. vem = förnamnet; text = vad, kort och börjar med ett verb;
  datum = när det ska vara klart, som "fre 19 dec", eller "" om inget sades.
- beslut: det som bestämdes, en mening var. tid = när i samtalet det bestämdes, som mm:ss ur utskriften.
- datum: datum och tider som nämndes för något som ska hända, som "tis 13 jan, 10.00" och vad som händer då.
- namn: för var och en av de andra i samtalet (de heter Andra, Andra 2 och så vidare i utskriften) vars förnamn framgår:
  talare = namnet i utskriften, namn = förnamnet. Ta inte med {namn}.
Ta bara med det som faktiskt sades. Hitta aldrig på namn, datum eller uppgifter. Tomma listor går bra."""


def mmss(s):
    s = max(0, int(s))
    return f"{s // 60:02d}:{s % 60:02d}"


def _overlapp(y, a, b):
    return max(0.0, min(y["slut"], b) - max(y["start"], a))


def _ids(kanal, d):
    """Rösterna i en kanal som id:n: <kanal> för den första, <kanal>2, <kanal>3 ... för de andra i den ordning de börjar
    tala. I mikrofonen är den första den starkaste rösten (den vid datorn), i datorns ljud den som talar mest."""
    tid = {}
    for a, b, t in d.get("delar", []):
        tid[t] = tid.get(t, 0) + b - a
    if len(tid) < 2:
        return {}
    if kanal == "mik":
        forst = max(tid, key=lambda t: (d.get("styrka", {}).get(str(t), -999), tid[t]))
    else:
        forst = max(tid, key=lambda t: tid[t])
    borjar = {t: min(a for a, _, x in d["delar"] if x == t) for t in tid}
    ids = {(kanal, forst): kanal}
    for i, t in enumerate(sorted((t for t in tid if t != forst), key=borjar.get), 2):
        ids[(kanal, t)] = f"{kanal}{i}"
    return ids


def _rosten(y, delar):
    """Rösten som täcker mest av yttrandet, annars den närmaste."""
    tal = {}
    for a, b, t in delar:
        tal[t] = tal.get(t, 0) + _overlapp(y, a, b)
    if tal and max(tal.values()) > 0:
        return max(tal, key=tal.get)
    if delar:
        mitt = (y["start"] + y["slut"]) / 2
        return min(delar, key=lambda d: min(abs(mitt - d[0]), abs(mitt - d[1])))[2]
    return None


def tilldela(samtal, delning):
    """Yttrandena med talare ur talaruppdelningen (delning: kanal -> talare.py:s svar). -> lista, eller None när ingen
    kanal hade fler än en röst."""
    ids = {}
    for kanal, d in delning.items():
        ids.update(_ids(kanal, d))
    if not ids:
        return None
    return [{**y, "talare": ids.get((y["kanal"], _rosten(y, delning.get(y["kanal"], {}).get("delar", []))), y["kanal"])}
            for y in samtal["yttranden"]]


def dela_talare(mapp, samtal):
    """Talaruppdelningen på samtalets WAV-filer. -> yttranden med talare, eller None när alla kanaler hade en röst var
    eller uppdelningen inte finns eller inte gick (då gäller kanalerna)."""
    kanaler = sorted({y["kanal"] for y in samtal.get("yttranden", [])})
    filer = [mapp / f"{k}.wav" for k in kanaler if (mapp / f"{k}.wav").exists()]
    if not filer:
        return None
    try:
        import talare
        sd = talare.delning()
    except (ImportError, RuntimeError) as e:
        print(f"{mapp.name}: ingen talaruppdelning ({type(e).__name__}), kanalerna gäller", flush=True)
        return None
    t = time.time()
    try:
        delning = {Path(f).stem: talare.dela(sd, f) for f in filer}
    except (OSError, ValueError, RuntimeError) as e:
        print(f"{mapp.name}: talaruppdelningen föll ({type(e).__name__}), kanalerna gäller", flush=True)
        return None
    roster = {k: len({x for _, _, x in d["delar"]}) for k, d in delning.items()}
    print(f"{mapp.name}: talaruppdelningen på {time.time() - t:.0f} s, röster per kanal {roster}", flush=True)
    return tilldela(samtal, delning)


def agare(samtal):
    """Namnet på den som talar i mikrofonen (namn i Anteckna:s config.json)."""
    return next((t["namn"] for t in samtal.get("talare", []) if t["id"] == "mik"), "Du")


def talarnamn(samtal, ytt):
    """id -> namnet i utskriften: mikrofonens ägare med sitt namn, de andra Andra, Andra 2 ... i den ordning de hörs."""
    namn = {"mik": agare(samtal)}
    for y in ytt:
        k = y.get("talare") or y["kanal"]
        if k not in namn:
            n = sum(1 for x in namn if x != "mik")
            namn[k] = "Andra" if n == 0 else f"Andra {n + 1}"
    return namn


def utskrift(samtal, ytt=None):
    ytt = ytt or samtal["yttranden"]
    namn = talarnamn(samtal, ytt)
    return "\n".join(f"[{mmss(y['start'])}] {namn[y.get('talare') or y['kanal']]}: {y['text']}" for y in ytt)


def fragan(samtal, ytt=None):
    d = datetime.fromisoformat(samtal["start"][:19])
    nar = f"{DAGAR[d.weekday()]} {d.day} {MAN[d.month - 1]} {d.year}, kl {d:%H.%M}"
    return [{"role": "system", "content": INSTRUKTION.format(namn=agare(samtal))},
            {"role": "user", "content": f"Samtalet hölls {nar} och var {round(samtal.get('langd_s', 0) / 60)} minuter.\n\n"
                                        f"Utskrift:\n{utskrift(samtal, ytt)}"}]


def sekunder(mm):
    try:
        m, s = str(mm).strip().split(":")[:2]
        return int(m) * 60 + int(s)
    except ValueError:
        return None


def _talarna(a, samtal, ytt):
    """id -> namn för de andra i samtalet: de delade talarna med sina platsnamn, och de namn modellen hört."""
    namn = talarnamn(samtal, ytt or samtal["yttranden"])
    id_av = {v: k for k, v in namn.items()}
    talare = {k: v for k, v in namn.items() if k != "mik" and ytt}
    for n in a.get("namn", []):
        k = id_av.get(str(n.get("talare", "")).strip())
        if k and k != "mik" and str(n.get("namn", "")).strip():
            talare[k] = n["namn"].strip()
    return talare


def anteckningar(svar, samtal, modell, tid, ytt=None):
    """Modellens svar som anteckningar.json. Med talaruppdelningen (ytt) följer yttrandena med, med talare per rad, och
    talarna får sina namn (fönstret läser dem)."""
    a = json.loads(svar)
    ut = {
        "titel": a["titel"].strip(),
        "oversikt": a["oversikt"].strip(),
        "gora": [{"vem": g.get("vem", ""), "text": g["text"], "datum": g.get("datum", "")} for g in a["gora"] if g.get("text")],
        "beslut": [{"text": b["text"], "tid": sekunder(b.get("tid"))} for b in a["beslut"] if b.get("text")],
        "datum": [d for d in a["datum"] if d.get("datum")],
        "talare": _talarna(a, samtal, ytt),
        "modell": modell,
        "sekunder": round(tid),
        "skapad": datetime.now().isoformat(timespec="seconds"),
    }
    if ytt:
        ut["yttranden"] = ytt
    return ut


def tomma():
    """Anteckningarna för ett samtal där inget sades."""
    return {"titel": "", "oversikt": "", "gora": [], "beslut": [], "datum": [], "talare": {}, "modell": "",
            "sekunder": 0, "skapad": datetime.now().isoformat(timespec="seconds")}


def skriv(mapp, data):
    fil = mapp / "anteckningar.json"
    tmp = fil.with_suffix(".tmp")
    tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
    tmp.replace(fil)


def _post(vag, kropp, timeout=3600):
    if not MODELL.startswith(("http://", "https://")):
        raise ValueError("ANTECKNA_MODELL ska vara en http-adress")
    req = urllib.request.Request(MODELL + vag, json.dumps(kropp).encode(), {"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=timeout) as r:  # nosec B310: bara http och https, kontrollerat ovan
        return json.load(r)


def chatt(meddelanden):
    """Ett svar från modellen, hållet till SCHEMA. -> (text, användning, modellens namn)"""
    d = _post("/v1/chat/completions", {
        "messages": meddelanden, "max_tokens": 2000, "temperature": 0.0, "top_k": 1, "seed": 16,
        "chat_template_kwargs": {"enable_thinking": False},
        "response_format": {"type": "json_schema", "json_schema": {"name": "anteckningar", "schema": SCHEMA}}})
    return d["choices"][0]["message"].get("content") or "", d.get("usage", {}), d.get("model") or "lokal modell"


def gor_ett(m):
    samtal = json.loads((m / "samtal.json").read_text(encoding="utf-8"))
    if not samtal.get("yttranden"):
        skriv(m, tomma())
        return
    t = time.time()
    ytt = dela_talare(m, samtal)
    svar, u, modell = chatt(fragan(samtal, ytt))
    skriv(m, anteckningar(svar, samtal, modell, time.time() - t, ytt))
    print(f"{m.name}: {len(samtal['yttranden'])} yttranden, {u.get('prompt_tokens')} + {u.get('completion_tokens')} token "
          f"på {time.time() - t:.0f} s", flush=True)


def gor(mappar):
    mappar = [m for m in mappar if (m / "samtal.json").exists()]
    if not mappar:
        print("inga samtal att göra")
        return 0
    for m in mappar:
        (m / "arbetar").write_text(datetime.now().isoformat(), encoding="utf-8")
    t0 = time.time()
    klara = 0
    for m in mappar:
        try:
            gor_ett(m)
            klara += 1
        except Exception as e:  # ett samtal som faller stoppar inte de andra; felets sort skrivs ut, aldrig innehållet
            print(f"{m.name}: föll ({type(e).__name__})", flush=True)
        finally:
            (m / "arbetar").unlink(missing_ok=True)
    print(f"{klara} av {len(mappar)} samtal fick anteckningar på {time.time() - t0:.0f} s")
    return klara


def utan_anteckningar(rot=None):
    """De stoppade samtalen som saknar anteckningar."""
    ut = []
    for m in sorted(Path(rot or ROT).glob("*/samtal.json")):
        d = m.parent
        if (d / "anteckningar.json").exists():
            continue
        try:
            if json.loads(m.read_text(encoding="utf-8")).get("pagar"):
                continue
        except ValueError:
            continue
        ut.append(d)
    return ut


def status(rot=None):
    alla = list(Path(rot or ROT).glob("*/samtal.json"))
    med = sum(1 for m in alla if (m.parent / "anteckningar.json").exists())
    print(f"{len(alla)} samtal, {med} med anteckningar, {len(utan_anteckningar(rot))} utan")


def main(a):
    sys.path.insert(0, str(HAR))
    if not a or a[0] == "status":
        status()
        return 0
    if a[0] == "alla":
        gor(utan_anteckningar())
        return 0
    return 0 if gor([Path(p) for p in a]) else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
