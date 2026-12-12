"""Hämtar talaruppdelningens två modeller från sherpa-onnx släpp på GitHub till mappen modeller bredvid skriptet (eller
ANTECKNA_TALARMODELLER), cirka 46 MB: pyannote segmentation 3.0 (MIT) och 3D-Speaker ERes2Net (Apache 2.0). Gratis och
utan konto. Varje fil kontrolleras mot sin SHA-256 innan den används; stämmer den inte tas den bort.

  python hamta_modeller.py
"""
import bz2
import hashlib
import io
import sys
import tarfile
import urllib.request
from pathlib import Path

from talare import EMB, M, SEG

REL = "https://github.com/k2-fsa/sherpa-onnx/releases/download"
SEG_URL = f"{REL}/speaker-segmentation-models/sherpa-onnx-pyannote-segmentation-3-0.tar.bz2"
EMB_URL = f"{REL}/speaker-recongition-models/3dspeaker_speech_eres2net_base_sv_zh-cn_3dspeaker_16k.onnx"
SHA = {
    SEG: "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079",
    EMB: "f1ee61be04000b50392a63442e5dd9feaea7e81dddd494d3647cf1c3d88a1498",
}
# Bara de här filerna packas upp ur arkivet med segmenteringsmodellen
SEG_FILER = ("model.onnx", "LICENSE")


def hamta(url):
    if not url.startswith("https://github.com/"):
        raise ValueError(url)
    with urllib.request.urlopen(url, timeout=300) as r:  # nosec B310: bara https://github.com/, kontrollerat ovan
        return r.read()


def stammer(fil):
    return fil.exists() and hashlib.sha256(fil.read_bytes()).hexdigest() == SHA[fil]


def kontrollera(fil):
    if not stammer(fil):
        fil.unlink(missing_ok=True)
        sys.exit(f"{fil.name}: kontrollsumman stämmer inte, filen är borttagen")


def segmentering():
    SEG.parent.mkdir(parents=True, exist_ok=True)
    with tarfile.open(fileobj=io.BytesIO(bz2.decompress(hamta(SEG_URL)))) as t:
        for m in t.getmembers():
            namn = Path(m.name).name
            if m.isfile() and namn in SEG_FILER and Path(m.name).parent.name == SEG.parent.name:
                (SEG.parent / namn).write_bytes(t.extractfile(m).read())
    kontrollera(SEG)


def inbaddning():
    EMB.parent.mkdir(parents=True, exist_ok=True)
    EMB.write_bytes(hamta(EMB_URL))
    kontrollera(EMB)


def main():
    if not stammer(SEG):
        segmentering()
    if not stammer(EMB):
        inbaddning()
    print(f"OK: talaruppdelningens modeller finns i {M}")


if __name__ == "__main__":
    main()
