"""Proven för anteckningarna: påhittade samtal genom frågan, talaruppdelningen, filen och hela flödet mot en påhittad
modellserver. Ingen modell och inget nät behövs."""
import json
import sys
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "anteckningar"))
import efter  # noqa: E402

SAMTAL = {"id": "2026-12-12-100200", "start": "2026-12-12T10:02:00", "langd_s": 66, "pagar": False,
          "talare": [{"id": "mik", "namn": "Kim"}, {"id": "ljud", "namn": "Andra"}],
          "yttranden": [{"kanal": "mik", "start": 1.4, "slut": 7.9, "text": "Påhittad mening ett."},
                        {"kanal": "ljud", "start": 9.5, "slut": 15, "text": "Påhittad mening två."}]}

# Högtalartelefonen: båda i mikrofonen, den starkaste rösten (1) är den vid datorn
TELEFON = {"start": "2026-12-12T10:02:00", "langd_s": 30, "talare": [{"id": "mik", "namn": "Kim"}],
           "yttranden": [{"kanal": "mik", "start": 1, "slut": 5, "text": "Ett."}, {"kanal": "mik", "start": 6, "slut": 9, "text": "Två."},
                         {"kanal": "mik", "start": 10, "slut": 14, "text": "Tre."}, {"kanal": "mik", "start": 20, "slut": 21, "text": "Fyra."}]}
DELNING = {"mik": {"delar": [[1.1, 5, 1], [6.2, 8.8, 0], [10, 13, 1], [13, 14.5, 0], [23, 24, 0]], "styrka": {"0": -31.0, "1": -22.0}}}

SVAR = {"titel": "Påhittat", "oversikt": "Påhittad.", "gora": [{"vem": "Kim", "text": "Gör", "datum": ""}],
        "beslut": [{"text": "Påhittat beslut.", "tid": "00:12"}], "datum": [], "namn": [{"talare": "Andra", "namn": "Maria"}]}


def samtal_i(mapp, samtal=SAMTAL):
    m = Path(mapp) / samtal["id"]
    m.mkdir()
    (m / "samtal.json").write_text(json.dumps(samtal, ensure_ascii=False), encoding="utf-8")
    return m


def test_fragan():
    f = efter.fragan(SAMTAL)
    assert "lördag 12 december 2026, kl 10.02" in f[1]["content"]
    assert "[00:09] Andra: Påhittad mening två." in f[1]["content"]
    assert "åt Kim" in f[0]["content"]


def test_agaren_utan_namn():
    assert efter.agare({"talare": []}) == "Du"


def test_filen(tmp_path):
    m = samtal_i(tmp_path)
    efter.skriv(m, efter.anteckningar(json.dumps(SVAR), SAMTAL, "prov", 1))
    a = json.loads((m / "anteckningar.json").read_text(encoding="utf-8"))
    assert a["beslut"][0]["tid"] == 12
    assert a["talare"] == {"ljud": "Maria"}
    assert "yttranden" not in a


def test_samtal_utan_anteckningar(tmp_path):
    m = samtal_i(tmp_path)
    pagar = samtal_i(tmp_path, {**SAMTAL, "id": "2026-12-12-110000", "pagar": True})
    assert efter.utan_anteckningar(tmp_path) == [m]
    efter.skriv(m, efter.tomma())
    assert efter.utan_anteckningar(tmp_path) == []
    assert pagar.exists()


def test_talaruppdelningen():
    ytt = efter.tilldela(TELEFON, DELNING)
    assert [y["talare"] for y in ytt] == ["mik", "mik2", "mik", "mik2"]
    assert "[00:06] Andra: Två." in efter.utskrift(TELEFON, ytt)


def test_en_rost_delas_inte():
    assert efter.tilldela(TELEFON, {"mik": {"delar": [[1, 14, 0]], "styrka": {"0": -20.0}}}) is None


def test_filen_med_talarna():
    ytt = efter.tilldela(TELEFON, DELNING)
    a = efter.anteckningar(json.dumps(SVAR), TELEFON, "prov", 1, ytt)
    assert a["talare"] == {"mik2": "Maria"}
    assert len(a["yttranden"]) == 4


def test_tiden_som_inte_gar_att_lasa():
    assert efter.sekunder("snart") is None
    assert efter.sekunder("01:05") == 65


class _Modellen(BaseHTTPRequestHandler):
    fragor = []

    def do_POST(self):
        kropp = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        _Modellen.fragor.append((self.path, kropp))
        ut = json.dumps({"model": "påhittad", "choices": [{"message": {"content": json.dumps(SVAR)}}],
                         "usage": {"prompt_tokens": 10, "completion_tokens": 5}}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.end_headers()
        self.wfile.write(ut)

    def log_message(self, *a):
        pass


@pytest.fixture
def modellen(monkeypatch):
    s = HTTPServer(("127.0.0.1", 0), _Modellen)
    threading.Thread(target=s.serve_forever, daemon=True).start()
    monkeypatch.setattr(efter, "MODELL", f"http://127.0.0.1:{s.server_address[1]}")
    _Modellen.fragor = []
    yield _Modellen.fragor
    s.shutdown()


def test_hela_flodet(tmp_path, modellen):
    m = samtal_i(tmp_path)
    assert efter.gor([m]) == 1
    vag, kropp = modellen[0]
    assert vag == "/v1/chat/completions"
    assert kropp["response_format"]["json_schema"]["schema"] == efter.SCHEMA
    a = json.loads((m / "anteckningar.json").read_text(encoding="utf-8"))
    assert a["titel"] == "Påhittat" and a["modell"] == "påhittad"
    assert not (m / "arbetar").exists()


def test_tomt_samtal_fragar_inte_modellen(tmp_path, modellen):
    m = samtal_i(tmp_path, {**SAMTAL, "yttranden": []})
    efter.gor([m])
    assert modellen == []
    assert json.loads((m / "anteckningar.json").read_text(encoding="utf-8"))["titel"] == ""


def test_bara_http(monkeypatch):
    monkeypatch.setattr(efter, "MODELL", "file:///etc/passwd")
    with pytest.raises(ValueError):
        efter.chatt([])
