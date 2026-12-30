"""Rifà le immagini per i social (cartella social) partendo dalle schermate in social/schermate.

    python strumenti/social.py [testo nel nome, per rifarne solo alcune]

Le schermate le fa il gruppo di prove «foto», che le lascia in %LOCALAPPDATA%\\Moosek-build\\foto\\social.
Serve Microsoft Edge, che disegna le pagine senza aprire finestre.
"""
import os, pathlib, struct, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT, SHOTS, FONTS = ROOT / 'social', ROOT / 'social' / 'schermate', ROOT / 'src/Moosek/Assets/Fonts'
EDGE = next(p for p in (pathlib.Path(os.environ[v]) / 'Microsoft/Edge/Application/msedge.exe' for v in ('ProgramFiles(x86)', 'ProgramFiles')) if p.exists())

# Il giallo del cartello, e i colori che Moosek ricava dalle copertine delle schermate: fondo e inchiostro.
YELLOW, PEACH, NIGHT, SEA = ('#FFC70F', '#1A1814'), ('#F4B69F', '#1D0F08'), ('#14162B', '#F6F5FF'), ('#005C69', '#EAFBFF')

# Le stesse misure di strumenti/marchio.py.
BARS = [(50, 47, 83, 14.5)] + [(50 + s * d, t, b, 6.4) for d, t, b in ((11.8, 40, 55), (20.4, 25, 55.5), (29, 18, 53), (37.6, 25, 49.5), (44.8, 33.5, 44.5)) for s in (1, -1)]
def mark(x, y, w, color):
    bars = ''.join(f'<rect x="{c - v / 2:.2f}" y="{t}" width="{v}" height="{b - t}" rx="{v / 2}"/>' for c, t, b, v in BARS)
    return f'<svg style="left:{x}px;top:{y}px;width:{w}px;height:{w * 65 / 96:.1f}px" viewBox="2 18 96 65" fill="{color}">{bars}</svg>'

def text(x, y, w, size, words, weight=700, lead=1.06, dim=1):
    return f'<p style="left:{x}px;top:{y}px;width:{w}px;font-size:{size}px;font-weight:{weight};line-height:{lead};opacity:{dim}">{words}</p>'

def shot(name, x, y, scale, crop=None):
    """Una schermata, o un suo ritaglio (sinistra, alto, larghezza, altezza) in punti dell'immagine."""
    width, height = struct.unpack('>II', (SHOTS / (name + '.png')).read_bytes()[16:24])
    cx, cy, cw, ch = crop or (0, 0, width, height)
    return (f'<div style="left:{x}px;top:{y}px;width:{cw * scale:.1f}px;height:{ch * scale:.1f}px;overflow:hidden">'
            f'<img src="{(SHOTS / (name + ".png")).as_uri()}" style="left:{-cx * scale:.1f}px;top:{-cy * scale:.1f}px;width:{width * scale:.1f}px"></div>')

LYRICS = (1112, 225, 1130, 790) # le righe del testo, intere
FIXES = (690, 200, 1670, 1000)  # le proposte di «Da sistemare»

pages = {}
def page(name, w, h, colors, *parts): pages[name] = (w, h, colors, ''.join(parts))

def slide(n, slug, colors, words, *parts, size=92):
    """Una pagina del carosello, 4:5."""
    page(f'carosello/{n} {slug}', 1080, 1350, colors, text(72, 76, 940, size, words), *parts)

# ---- Profilo: tutto sta dentro il cerchio in cui lo tagliano
page('profilo/giallo', 1080, 1080, YELLOW, mark(220, 323, 640, YELLOW[1]))
page('profilo/scuro', 1080, 1080, YELLOW[::-1], mark(220, 323, 640, YELLOW[0]))

# ---- Copertine dei profili
CLAIM = 'Per chi la musica<br>ce l’ha ancora nei file'
page('copertine/facebook', 1640, 624, PEACH, text(250, 200, 640, 58, CLAIM), text(250, 344, 640, 32, 'Moosek, lettore musicale per Windows', 500), shot('album', 900, 96, .62))
page('copertine/x', 1500, 500, PEACH, text(410, 150, 530, 48, CLAIM), text(410, 270, 530, 27, 'Moosek, lettore musicale per Windows', 500), shot('album', 960, 70, .5))
page('copertine/linkedin', 2256, 382, YELLOW, text(560, 92, 1000, 76, CLAIM), text(560, 272, 900, 36, 'Moosek, lettore musicale per Windows', 500), mark(1560, 62, 620, YELLOW[1]))
page('copertine/youtube', 2560, 1440, YELLOW, mark(1470, 535, 540, YELLOW[1]), text(530, 600, 900, 84, CLAIM), text(530, 800, 860, 40, 'Moosek, lettore musicale per Windows', 500))

# ---- Carosello per Instagram, Facebook e LinkedIn
slide(1, 'apertura', YELLOW, 'Per chi la musica ce l’ha ancora nei file', mark(72, 560, 936, YELLOW[1]), text(72, 1236, 936, 42, 'Moosek, lettore musicale per Windows', 500), size=124)
slide(2, 'colore', PEACH, 'Prende il colore dal disco che ascolti', shot('album', 42, 330, .72))
slide(3, 'testo', PEACH, 'Le parole scorrono con la voce', shot('testo', 72, 400, .84, LYRICS), text(72, 1236, 936, 40, 'Un clic su una riga, e la canzone va lì.', 500), size=92)
slide(4, 'equalizzatore', NIGHT, 'Dieci bande, senza distorcere', shot('equalizzatore', 72, 330, 1.02, (1442, 96, 918, 850)), text(72, 1240, 936, 40, 'Nove regolazioni pronte, oppure a mano.', 500))
slide(5, 'in ordine', SEA, 'Trova i dati scritti male, e decidi tu', shot('sistemare', 72, 330, .78, FIXES), text(72, 1168, 936, 40, 'Trova anche doppioni, dati mancanti e copertine sbagliate. Tutto si annulla.', 500, 1.25))
slide(6, 'playlist', YELLOW, 'Playlist che si riempiono da sole', shot('regole', 72, 330, 1.02, (1442, 96, 918, 1200)))
slide(7, 'leggero', NIGHT, 'Un file da 1,7&nbsp;MB. Si&nbsp;apre in circa un&nbsp;secondo', shot('mini', 72, 600, 1.115), text(72, 1168, 936, 40, 'Anche con migliaia di brani. E quando lo chiudi non lascia niente in funzione.', 500, 1.25))
slide(8, 'chiusura', YELLOW, 'Niente account, niente pubblicità. Solo la tua musica', mark(72, 700, 560, YELLOW[1]), text(72, 1180, 936, 42, 'Moosek<br>Per Windows 10 e 11', 500, 1.25), size=108)

# ---- Post orizzontali, 16:9, per X e LinkedIn
def wide(slug, colors, words, *parts): page('orizzontali/' + slug, 1600, 900, colors, text(72, 72, 470, 72, words), mark(72, 760, 120, colors[1]), *parts)
wide('colore', PEACH, 'Prende il colore dal disco che ascolti', shot('album', 600, 72, .62))
wide('testo', PEACH, 'Le parole scorrono con la voce', shot('testo', 600, 72, .8, (1112, 225, 1130, 1035)))
wide('equalizzatore', NIGHT, 'Dieci bande, senza distorcere', shot('equalizzatore', 640, 72, .98, (1442, 96, 918, 850)))
wide('in ordine', SEA, 'Trova i dati scritti male, e decidi tu', shot('sistemare', 600, 72, .74, FIXES))
wide('scuro', NIGHT, 'Chiaro di giorno, scuro di notte', shot('scuro', 600, 72, .62))
page('orizzontali/anteprima del link', 1200, 630, YELLOW, text(64, 60, 1000, 84, CLAIM), mark(700, 262, 436, YELLOW[1]), text(64, 480, 560, 36, 'Moosek<br>Lettore musicale per Windows', 500, 1.25))

# ---- Post quadrato
page('quadrati/annuncio', 1080, 1080, YELLOW, text(72, 72, 936, 92, CLAIM), mark(72, 380, 740, YELLOW[1]), text(72, 962, 936, 40, 'Moosek, lettore musicale per Windows', 500))
page('quadrati/mini', 1080, 1080, NIGHT, text(72, 72, 936, 96, 'Resta piccolo, in primo piano, mentre lavori'), shot('mini', 72, 520, 1.115))

# ---- Storie: 9:16, con testo e immagini lontani dai bordi che le app coprono (250 punti sopra, 340 sotto)
def story(n, slug, colors, words, *parts): page(f'storie/{n} {slug}', 1080, 1920, colors, text(72, 270, 936, 104, words), *parts)
story(1, 'apertura', YELLOW, 'Per chi la musica ce l’ha ancora nei file', mark(72, 800, 936, YELLOW[1]), text(72, 1500, 936, 44, 'Moosek, lettore musicale per Windows', 500))
story(2, 'colore', PEACH, 'Prende il colore dal disco che ascolti', shot('album', 24, 600, .95))
story(3, 'testo', PEACH, 'Le parole scorrono con la voce', shot('testo', 72, 660, .84, (1112, 225, 1130, 1010)))
story(4, 'equalizzatore', NIGHT, 'Dieci bande, senza distorcere', shot('equalizzatore', 72, 580, 1.1, (1442, 96, 918, 960)))

FACES = ''.join(f'@font-face{{font-family:Park;font-weight:{w};src:url("{(FONTS / f"NationalPark-{n}.ttf").as_uri()}")}}' for w, n in ((400, 'Regular'), (500, 'Medium'), (600, 'SemiBold'), (700, 'Bold')))

def draw(item):
    name, (w, h, (ground, ink), body) = item
    target = OUT / (name + '.png')
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as temp:
        html = pathlib.Path(temp) / 'pagina.html'
        html.write_text(f'<!doctype html><html lang="it"><meta charset="utf-8"><style>{FACES}*{{margin:0}}body{{width:{w}px;height:{h}px;overflow:hidden;position:relative;background:{ground};color:{ink};font-family:Park}}'
                        f'p,svg,div,img{{position:absolute}}p{{text-wrap:balance;letter-spacing:-.005em}}</style><body>{body}</body></html>', encoding='utf-8')
        subprocess.run([str(EDGE), '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', '--force-device-scale-factor=1', '--allow-file-access-from-files', f'--user-data-dir={temp}/profilo',
                        '--virtual-time-budget=3000', f'--window-size={w},{h}', f'--screenshot={target}', html.as_uri()], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=90)
    size = struct.unpack('>II', target.read_bytes()[16:24])
    if size != (w, h): raise SystemExit(f'{name}: {size} invece di {(w, h)}')
    return f'{name}.png  {w}×{h}'

if __name__ == '__main__':
    wanted = sys.argv[1].lower() if len(sys.argv) > 1 else ''
    with ThreadPoolExecutor(4) as pool:
        for line in pool.map(draw, [p for p in pages.items() if wanted in p[0].lower()]): print(line)
