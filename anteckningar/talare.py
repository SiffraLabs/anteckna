"""Talaruppdelningen i Anteckna: vem som talar när i en WAV-fil, med sherpa-onnx i processorn.

Behövs när två röster hörs i samma kanal, till exempel högtalartelefonen: du och den andra i telefonen hörs båda i
mikrofonen. Två öppna modeller, pyannote segmentation 3.0 (MIT) och 3D-Speaker ERes2Net (Apache 2.0), hämtade av
hamta_modeller.py till mappen modeller bredvid skriptet (eller ANTECKNA_TALARMODELLER). Inget lämnar datorn.

  python talare.py <fil.wav> [<fil.wav> ...]

Skriver JSON på standard ut, en post per fil: {"fil": ..., "sekunder": ..., "delar": [[start, slut, talare], ...],
"styrka": {talare: dB}}. styrka är medelnivån i talarens delar; i mikrofonen är den starkaste den som sitter vid datorn.
Bara tider och tal, aldrig vad som sades.
"""
import json
import os
import sys
import wave
from pathlib import Path

import numpy as np

M = Path(os.environ.get("ANTECKNA_TALARMODELLER") or Path(__file__).resolve().parent / "modeller")
SEG = M / "sherpa-onnx-pyannote-segmentation-3-0" / "model.onnx"
EMB = M / "3dspeaker_eres2net_base_16k.onnx"
TROSKEL = 0.7   # avståndet mellan röster som räknas som två talare; högre ger färre talare


def las(fil):
    with wave.open(str(fil)) as w:
        if w.getsampwidth() != 2:
            raise ValueError(f"{fil}: bara 16 bitar")
        x = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768
        if w.getnchannels() > 1:
            x = x.reshape(-1, w.getnchannels()).mean(axis=1)
        return x, w.getframerate()


def delning(troskel=TROSKEL):
    import sherpa_onnx
    if not (SEG.exists() and EMB.exists()):
        raise RuntimeError("talaruppdelningens modeller saknas (kör hamta_modeller.py)")
    c = sherpa_onnx.OfflineSpeakerDiarizationConfig(
        segmentation=sherpa_onnx.OfflineSpeakerSegmentationModelConfig(
            pyannote=sherpa_onnx.OfflineSpeakerSegmentationPyannoteModelConfig(model=str(SEG)), num_threads=4),
        embedding=sherpa_onnx.SpeakerEmbeddingExtractorConfig(model=str(EMB), num_threads=4),
        clustering=sherpa_onnx.FastClusteringConfig(num_clusters=-1, threshold=troskel),
        min_duration_on=0.3, min_duration_off=0.5)
    if not c.validate():
        raise RuntimeError("talaruppdelningens modeller går inte att läsa (kör hamta_modeller.py)")
    return sherpa_onnx.OfflineSpeakerDiarization(c)


def dela(sd, fil):
    x, sr = las(fil)
    if sr != sd.sample_rate:
        # Anteckna sparar 16 kHz; annat räknas om enkelt (linjärt), det räcker för att skilja röster
        n = int(len(x) * sd.sample_rate / sr)
        x = np.interp(np.linspace(0, len(x) - 1, n), np.arange(len(x)), x).astype(np.float32)
        sr = sd.sample_rate
    ut = {"fil": str(fil), "sekunder": round(len(x) / sr, 2), "delar": [], "styrka": {}}
    if len(x) < sr:   # under en sekund: inget att dela
        return ut
    delar = [[round(r.start, 2), round(r.end, 2), int(r.speaker)] for r in sd.process(x).sort_by_start_time()]
    energi = {}
    for a, b, t in delar:
        y = x[int(a * sr):int(b * sr)]
        if len(y):
            e = energi.setdefault(t, [0.0, 0])
            e[0] += float(np.sum(y * y))
            e[1] += len(y)
    ut["delar"] = delar
    ut["styrka"] = {str(t): round(10 * np.log10(s / max(n, 1) + 1e-12), 1) for t, (s, n) in energi.items()}
    return ut


if __name__ == "__main__":
    filer = sys.argv[1:]
    if not filer:
        sys.exit(__doc__)
    sd = delning()
    print(json.dumps([dela(sd, f) for f in filer]))
