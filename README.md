<img src="docs/bilder/anteckna.svg" width="96" alt="Anteckna">

# Anteckna

**Gratis mötesanteckningar på svenska för Windows. Allt stannar i din dator.**  
*Byggt av [SiffraLabs](https://siffralabs.se), som också gör [Diktera](https://github.com/SiffraLabs/diktera).*

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-blue.svg)](#installation)

---

## Vad är Anteckna?

Anteckna ligger vid klockan i Windows. Tryck **Ctrl+Alt+A** när ett samtal börjar, så skriver Anteckna ut vad som sägs
medan samtalet pågår. När du stoppar får du ett fönster med utskriften och talarnas tidslinje. Knappen **Kopiera
samtalet** lägger hela samtalet som text i urklipp, med tider och vem som sa vad, så att du kan klistra in det där du
vill, till exempel i den språkmodell du själv använder för att få en sammanfattning.

<p>
<img src="docs/bilder/fonster.png" width="620" alt="Fönstret efter ett påhittat samtal mellan två personer: tidslinjen och utskriften">
<img src="docs/bilder/panel.png" width="200" alt="Panelen under samtalet: tiden, talarna och utskriften medan den växer">
</p>

- **Talet blir text i datorn** med [Dikteras](https://github.com/SiffraLabs/diktera) talmodell för svenska
  ([KlangAI/pianissimo-sv-onnx](https://huggingface.co/KlangAI/pianissimo-sv-onnx)) i processorn. Anteckna startar en
  egen kopia av Dikteras talmotor på en ledig port, så att Diktera och Anteckna inte stör varandra.
- **Talarna hålls isär.** Mikrofonen (du) och datorns ljud (de andra i ett samtal på datorn) spelas in var för sig. Hörs
  båda rösterna i mikrofonen, till exempel ett telefonsamtal genom headsetet eller en högtalartelefon, delar Anteckna
  rösterna av sig själv när samtalet är slut, med [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) i datorn.
- **Ordlistan lär sig.** Klicka i en rad och rätta den, så läggs orden du bytte i din egen ordlista och blir rätt i nästa
  samtal.
- **Inget skickas någonstans.** Ljudet och utskriften sparas i `%LOCALAPPDATA%\Anteckna\samtal`, utanför Dokument, så att
  de inte heller synkas till OneDrive.
- **Spelar aldrig in av sig själv.** Bara när du trycker Ctrl+Alt+A eller väljer det vid ikonen.

**Status:** Anteckna 0.2 är en tidig version. Den är provad med påhittade samtal, uppspelade i stället för mikrofonen
och datorns ljud (`--prov`, se nedan).

---

## Installation

1. Installera [Diktera](https://github.com/SiffraLabs/diktera/releases/latest) först. Anteckna använder dess talmotor.
2. Ladda ner **`Anteckna-x.y.z-Windows-x64.exe`** under [Releases](https://github.com/SiffraLabs/anteckna/releases),
   lägg den var du vill och starta den. Ikonen **An** dyker upp vid klockan. Det är hela programmet: en fil, utan
   installation. Kontrollsumman står i `SHA256SUMS.txt` i samma release.
   > Anteckna är inte signerad med ett köpt certifikat, så Windows SmartScreen kan visa *Windows skyddade din dator*.
   > Klicka på **Mer info → Kör ändå**.

Anteckna ser själv efter en ny version på GitHub, 20 sekunder efter start och sedan var fjärde timme. Finns en, visas en
ruta nere till höger. **Uppdatera** hämtar den nya filen, kontrollerar den mot kontrollsumman som GitHub räknat fram,
byter ut programfilen och startar om. Samtalen och inställningarna ligger kvar. Under ett samtal väntar rutan tills
samtalet är slut.

### Användning

- **Ctrl+Alt+A** startar och stoppar. Under samtalet syns en mörk panel till höger med tiden, talarna och utskriften.
  Den ligger ovanpå allt men tar inte fokus från samtalet.
- Efteråt öppnas fönstret: tidigare samtal till vänster, talarnas tidslinje överst och utskriften under.
- **Personer i samtalet:** hördes allt i mikrofonen avgör Anteckna själv om ni var en eller två när du stoppar. Var ni
  fler, eller blev det fel, väljer du hur många ni var (1–5), så delas rösterna om. Första gången hämtas två öppna
  modeller (cirka 46 MB, se nedan). Klicka på ett namn för att byta det, till exempel från *Andra* till den du pratade med.
- **Rätta en rad** genom att klicka i texten. Enter sparar och Esc ångrar. Orden du bytte läggs i din ordlista (se nedan).
- **Kopiera samtalet** lägger titeln, datumet, talarna och varje yttrande med tid och namn i urklipp.
- **Byt namn och radera** ett samtal under **⋯** bredvid det, eller högerklicka på det i listan. Ett raderat samtal hamnar
  i Papperskorgen.
- **Högerklicka på ikonen** vid klockan för menyn: starta och stoppa, samtalen, mikrofonen, inställningarna och ny
  version. Vänsterklick öppnar fönstret.

### Inställningar

Mikrofonen väljs själv: den som Windows använder för samtal. Vill du använda en annan väljer du den i menyn vid ikonen
eller under **Inställningar → Mikrofon**, där du också ser att den hör dig. Under **Allmänt** skriver du ditt namn, det
som står vid mikrofonen, och väljer om Anteckna ska starta med Windows.

Inställningarna sparas i `%APPDATA%\Anteckna\config.json`. Loggen `%LOCALAPPDATA%\Anteckna\anteckna.log` innehåller bara
tider och antal, aldrig vad som sades.

### Ordlistan

Talmotorn hör ibland fel på ord den inte känner, som *kravspel* för *kravspec*. Anteckna rättar dem med två listor:

- **Grundlistan** följer med programmet (`windows/Anteckna/grundlista.json`): allmänna ord som alla får. Inga namn.
- **Din lista** i `%APPDATA%\Anteckna\ordlista.json` börjar tom och finns bara i din dator. När du rättar en rad i
  fönstret läggs orden du bytte där (högst tre ord åt gången), och Anteckna säger vad den lärt sig. Vanliga småord, ord
  som bara fått liten bokstav och tillägg lärs inte. Rättar du tillbaka ett ord som listan ändrat tas det bort ur listan.

Filen har samma form som Dikteras ordlista, `{"hört": "rätt"}`, och går att fylla på med ett eget skript; Anteckna läser
om den när den ändras. Ett hört ord med stor bokstav (*Lund*) rättas bara när det står exakt så, så att vanliga ord
(*lund*) får vara. Din lista går före grundlistan.

### Talaruppdelningen

Hördes hela samtalet i mikrofonen delar Anteckna mikrofonen i två röster när du stoppar och jämför dem. Är de olika nog
blir det två talare, annars en. Väljer du själv hur många ni var gäller det. Första gången hämtar Anteckna två öppna modeller till `%LOCALAPPDATA%\Anteckna\modeller` och
kontrollerar dem mot sina SHA-256: pyannote segmentation 3.0 (MIT) och 3D-Speaker ERes2Net (Apache 2.0), i de versioner
som [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) ger ut. Sedan sker allt i datorn. Hörs de andra i datorns ljud
är mikrofonen du och datorns ljud delas på de andra. Sitter ni vid samma mikrofon är den starkaste rösten du och de
andra heter Andra, Andra 2 och så vidare tills du ger dem namn.

---

## Bygga och prova

```powershell
dotnet publish windows\Anteckna\Anteckna.csproj -c Release -r win-x64 -o dist   # .NET SDK i versionen i global.json
dotnet test --project windows\Anteckna.Karna.Tests
```

Bygget blir en enda fil, `dist\Anteckna.exe`. Paketen är låsta i `packages.lock.json` i varje projekt och måste vara
signerade enligt `nuget.config`, och GitHubs byggmoduler är låsta på en commit.

Logiken som inte rör fönster, ljud eller Windows (samtalen, ordlistan, inställningarna, uppdateringen, talmotorns
anslutning, rösterna och talaruppdelningen) ligger i `windows/Anteckna.Karna`, och proven för den i
`windows/Anteckna.Karna.Tests` går att köra på Windows, Linux och macOS.

Provläget spelar två WAV-filer i realtid i stället för mikrofonen och datorns ljud, i en egen datamapp, och sparar bilder
av panelen och fönstret:

```powershell
$env:ANTECKNA_SAMTAL = "C:\prov\samtal"; $env:ANTECKNA_BILD = "C:\prov\bilder"
Anteckna.exe --prov mik.wav ljud.wav
Anteckna.exe --visa <samtalets id>
Anteckna.exe --bilder C:\prov\bilder   # menyn, rutan om ny version och inställningarna
```

Med `ANTECKNA_SAMTAL` hamnar också inställningarna, loggen och modellerna i provmappen, så att provet kan köras bredvid
en Anteckna som redan är igång.

---

## English summary

**Anteckna** is a free, MIT-licensed meeting note taker for Windows, in Swedish, that keeps everything on your own
computer. Press Ctrl+Alt+A when a call starts: the microphone and the computer's audio are transcribed separately and live
with Diktera's local Swedish speech model. Afterwards you can tell Anteckna how many people took part, and it separates
the voices locally with sherpa-onnx. One button copies the whole conversation as text, ready to paste into the language
model of your choice. Anteckna is a single executable that updates itself from GitHub releases, checking the SHA-256
digest before replacing itself. Early version, tested with simulated calls.

Built and maintained by **[SiffraLabs](https://siffralabs.se)**.

The bundled Be Vietnam Pro font is licensed under the SIL Open Font License 1.1 (`windows/Anteckna/webb/typsnitt/OFL.txt`).
