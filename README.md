<img src="docs/bilder/anteckna.svg" width="96" alt="Anteckna">

# Anteckna

**Gratis mötesanteckningar på svenska för Windows. Allt stannar i din dator.**  
*Byggt av [SiffraLabs](https://siffralabs.se), som också gör [Diktera](https://github.com/SiffraLabs/diktera).*

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-blue.svg)](#installation)

---

## Vad är Anteckna?

Anteckna ligger vid klockan i Windows. Tryck **Ctrl+Alt+A** när ett samtal börjar, så skriver Anteckna ut vad som sägs
medan samtalet pågår. Mikrofonen (du) och datorns ljud (de andra i samtalet) spelas in var för sig, så att talarna hålls
isär. När du stoppar får du ett fönster med utskriften, talarnas tidslinje och, om du har en språkmodell i datorn,
anteckningar: översikt, vem gör vad, beslut och datum.

<p>
<img src="docs/bilder/fonster.png" width="620" alt="Fönstret efter ett påhittat samtal: översikt, vem gör vad, beslut och datum">
<img src="docs/bilder/panel.png" width="200" alt="Panelen under samtalet: tiden, talarna och utskriften medan den växer">
</p>

- **Talet blir text i datorn** med [Dikteras](https://github.com/SiffraLabs/diktera) talmodell för svenska
  ([KlangAI/pianissimo-sv-onnx](https://huggingface.co/KlangAI/pianissimo-sv-onnx)) i processorn. Anteckna startar en
  egen kopia av Dikteras talmotor på en ledig port, så att Diktera och Anteckna inte stör varandra.
- **Anteckningarna skrivs av en språkmodell i datorn**, med [llama.cpp](https://github.com/ggml-org/llama.cpp).
- **Inget skickas någonstans.** Ljudet, utskriften och anteckningarna sparas i `%LOCALAPPDATA%\Anteckna\samtal`,
  utanför Dokument, så att de inte heller synkas till OneDrive.
- **Startar aldrig av sig själv.** Bara när du trycker Ctrl+Alt+A eller väljer det vid ikonen.

**Status:** Anteckna 0.1 är en tidig version. Den är provad med påhittade samtal, uppspelade i stället för mikrofonen
och datorns ljud (`--prov`, se nedan), inte med ett riktigt samtal än.

---

## Installation

1. Installera [Diktera](https://github.com/SiffraLabs/diktera/releases/latest) först. Anteckna använder dess talmotor.
2. Ladda ner **`Anteckna-x.y.z-Windows-x64.zip`** under [Releases](https://github.com/SiffraLabs/anteckna/releases),
   packa upp den var du vill och starta `Anteckna.exe`. Ikonen **An** dyker upp vid klockan.
   Kontrollsumman står i `SHA256SUMS.txt` bredvid zip-filen.
   > Anteckna är inte signerad med ett köpt certifikat, så Windows SmartScreen kan visa *Windows skyddade din dator*.
   > Klicka på **Mer info → Kör ändå**.

### Användning

- **Ctrl+Alt+A** startar och stoppar. Under samtalet syns en mörk panel till höger med tiden, talarna och utskriften.
  Den ligger ovanpå allt men tar inte fokus från samtalet.
- Efteråt öppnas fönstret: tidigare samtal till vänster, talarnas tidslinje överst, sammanfattningen under och
  utskriften som en egen flik.
- Klicka på ikonen vid klockan för att öppna fönstret igen.

### Inställningar

`%APPDATA%\Anteckna\config.json` skrivs första gången Anteckna startar:

| | |
|---|---|
| `namn` | Ditt namn, det som står vid mikrofonen |
| `motor` | Dikteras talmotor (standard: `%LOCALAPPDATA%\Programs\Diktera\server\diktera-server.exe`) |
| `port` | 0 = en ledig port väljs varje gång |
| `tradar` | Processortrådar för talmotorn (standard 4) |
| `anteckningar` | Kommandot bakom knappen **Gör dem nu**, se nedan. Tomt: knappen syns inte |

Loggen `%LOCALAPPDATA%\Anteckna\anteckna.log` innehåller bara tider och antal, aldrig vad som sades.

---

## Anteckningarna med en språkmodell i datorn

`anteckningar/efter.py` läser utskriften och skriver `anteckningar.json` bredvid samtalet, som fönstret visar. Det
använder bara Pythons standardbibliotek och pratar med en **llama.cpp-server** på den egna datorn (eller en annan server
med OpenAI:s gränssnitt för chat completions och stöd för JSON-schema).

1. Hämta [llama.cpp](https://github.com/ggml-org/llama.cpp/releases) och en instruktionsmodell som skriver bra svenska i
   GGUF-format. Vi har provat med **Qwen4-35B-A3B** (UD-IQ4_XS). Den kräver ett stort arbetsminne; en mindre modell går
   fortare men skriver sämre anteckningar.
2. Starta servern:

   ```powershell
   llama-server -m modellen.gguf -c 16384 --jinja --host 127.0.0.1 --port 8080
   ```

3. Kör anteckningarna (Python 3.11 eller senare):

   ```powershell
   python anteckningar\efter.py alla       # alla stoppade samtal som saknar anteckningar
   python anteckningar\efter.py status     # hur många samtal som har anteckningar
   ```

   En annan adress än `http://127.0.0.1:8080` anges med miljövariabeln `ANTECKNA_MODELL`.

4. Vill du ha knappen **Gör dem nu** i fönstret: sätt `anteckningar` i `config.json` till kommandot, till exempel
   `"python C:\\anteckna\\anteckningar\\efter.py"`. Samtalets mapp läggs till sist.

### Talaruppdelningen (valfri)

Hörs två röster i samma kanal, till exempel när du och den andra båda hörs i mikrofonen i en högtalartelefon, delar
`anteckningar/talare.py` kanalen med [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) i processorn innan modellen
läser. I mikrofonen är den starkaste rösten du; de andra heter Andra, Andra 2 och så vidare tills modellen hört deras namn.

```powershell
python -m venv .venv
.venv\Scripts\python -m pip install --require-hashes -r requirements.txt
.venv\Scripts\python anteckningar\hamta_modeller.py
```

`hamta_modeller.py` hämtar två öppna modeller (cirka 46 MB) från sherpa-onnx släpp på GitHub, pyannote segmentation 3.0
(MIT) och 3D-Speaker ERes2Net (Apache 2.0), och kontrollerar dem mot sina SHA-256. Kör sedan `efter.py` med samma Python.
Utan sherpa-onnx gäller kanalerna: mikrofonen är du och datorns ljud de andra.

---

## Bygga och prova

```powershell
dotnet build windows\Anteckna\Anteckna.csproj -c Release   # .NET SDK i versionen i global.json
pip install --require-hashes --no-deps -r requirements-dev.txt
pytest
```

Paketen är låsta: NuGet-paketen i `windows/Anteckna/packages.lock.json` (och måste vara signerade enligt `nuget.config`),
Python-paketen med hashar i `requirements.txt` och `requirements-dev.txt`, och GitHubs byggmoduler på en commit.

Provläget spelar två WAV-filer i realtid i stället för mikrofonen och datorns ljud, i en egen datamapp, och sparar bilder
av panelen och fönstret:

```powershell
$env:ANTECKNA_SAMTAL = "C:\prov\samtal"; $env:ANTECKNA_BILD = "C:\prov\bilder"
Anteckna.exe --prov mik.wav ljud.wav
Anteckna.exe --visa <samtalets id>
```

---

## English summary

**Anteckna** is a free, MIT-licensed meeting note taker for Windows, in Swedish, that keeps everything on your own
computer. Press Ctrl+Alt+A when a call starts: the microphone and the computer's audio are transcribed separately and live
with Diktera's local Swedish speech model. Afterwards a local language model (llama.cpp) writes an overview, action items,
decisions and dates. Optional speaker diarization with sherpa-onnx separates two voices in the same channel. Early
version, tested with simulated calls.

Built and maintained by **[SiffraLabs](https://siffralabs.se)**.

The bundled Be Vietnam Pro font is licensed under the SIL Open Font License 1.1 (`windows/Anteckna/webb/typsnitt/OFL.txt`).
