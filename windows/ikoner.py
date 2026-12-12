"""Ritar Anteckna-märket som ikoner: grundämnesrutan med An.
Redo: marin ruta med himmel-An. Antecknar: himmel ruta med marin An och röd prick, som .ruta.spelar i app.css.
Kör: python3 ikoner.py   (skriver Anteckna/Resurser/*.ico)"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

HAR = Path(__file__).resolve().parent
RES = HAR / 'Anteckna' / 'Resurser'
MARIN, HIMMEL, ROD = (6, 26, 70), (122, 208, 249), (229, 72, 77)
TYP = RES / 'BeVietnamPro-600.ttf'
STOR = [16, 20, 24, 32, 40, 48, 64, 256]


def ruta(px, bg, fg, prick=False):
    k = 8
    S = px * k
    im = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    m = 0 if px < 32 else round(S * .03)
    d.rounded_rectangle((m, m, S - 1 - m, S - 1 - m), radius=round(S * .2), fill=bg)
    f = ImageFont.truetype(str(TYP), round(S * .5))
    b = d.textbbox((0, 0), 'An', font=f)
    w, h = b[2] - b[0], b[3] - b[1]
    d.text(((S - w) / 2 - b[0] - S * .01, (S - h) / 2 - b[1]), 'An', font=f, fill=fg)
    if prick:
        r = S * .19
        cx, cy = S - r - S * .01, r + S * .01
        d.ellipse((cx - r - S * .04, cy - r - S * .04, cx + r + S * .04, cy + r + S * .04), fill=(255, 255, 255))
        d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=ROD)
    return im.resize((px, px), Image.LANCZOS)


def ico(namn, bg, fg, prick=False):
    bilder = [ruta(p, bg, fg, prick) for p in STOR]
    bilder[-1].save(RES / namn, sizes=[(p, p) for p in STOR], append_images=bilder[:-1])


if __name__ == '__main__':
    ico('anteckna.ico', MARIN, HIMMEL)
    ico('antecknar.ico', HIMMEL, MARIN, prick=True)
    ruta(256, MARIN, HIMMEL).save(HAR / 'Anteckna' / 'webb' / 'marke.png')
    print('ikoner klara')
