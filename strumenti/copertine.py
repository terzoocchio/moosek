# Le copertine inventate delle immagini del README: forme semplici, disegnate grandi e poi ridotte.
# uso: python strumenti/copertine.py tests/Moosek.Tests/Samples/copertine
import math, os, random, sys
from PIL import Image, ImageDraw, ImageFont
N = 1600
FONTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'Moosek', 'Assets', 'Fonts')
def font(size): return ImageFont.truetype(os.path.join(FONTS, 'NationalPark-Bold.ttf'), size)
def new(c): im = Image.new('RGB', (N, N), c); return im, ImageDraw.Draw(im)
def save(im, name): im.resize((640, 640), Image.LANCZOS).save(os.path.join(sys.argv[1], name + '.jpg'), quality=86, optimize=True)

# 1 Quasi estate: il sole a strisce sul mare
im, d = new('#F4B8A0')
d.ellipse((330, 260, 1270, 1200), fill='#E4472F')
for i in range(9): y = 760 + i * 52; d.rectangle((300, y, 1300, y + 8 + i * 4), fill='#F4B8A0')
d.rectangle((0, 1240, N, N), fill='#1F4E5F'); d.text((110, 1330), 'Quasi estate', font=font(150), fill='#F4B8A0'); save(im, 'Quasi estate')

# 2 Binari: linee che convergono
im, d = new('#0F3B3A')
for i in range(-9, 10): d.line((800 + i * 26, 380, 800 + i * 260, N), fill='#E9D8A6' if i % 3 else '#CA6702', width=12 if i % 3 else 26)
d.rectangle((0, 0, N, 380), fill='#0A2A2A'); d.ellipse((690, 160, 910, 380), fill='#E9D8A6'); d.text((110, 110), 'Binari', font=font(170), fill='#E9D8A6'); save(im, 'Binari')

# 3 Sale: onde
im, d = new('#E8F1F2')
for k in range(11):
    pts = [(x, 420 + k * 112 + 46 * math.sin(x / 150 + k * 0.9)) for x in range(0, N + 20, 10)]
    d.polygon(pts + [(N, N), (0, N)], fill=['#CFE3E5', '#A9CED3', '#7FB6BE', '#57A0AC', '#368A99', '#247585', '#1A6070', '#134D5C', '#0E3C49', '#0A2D38', '#071F28'][k])
d.text((110, 110), 'Sale', font=font(220), fill='#134D5C'); save(im, 'Sale')

# 4 Notte di San Rocco: fuochi
im, d = new('#14162B'); random.seed(8)
for cx, cy, r, c in ((520, 560, 430, '#F2A541'), (1130, 440, 300, '#E86A92'), (1080, 1010, 380, '#F7F3E3')):
    for a in range(0, 360, 12):
        for t in (0.35, 0.55, 0.75, 0.95):
            x, y, s = cx + r * t * math.cos(math.radians(a)), cy + r * t * math.sin(math.radians(a)), 5 + 13 * t
            d.ellipse((x - s, y - s, x + s, y + s), fill=c)
d.text((110, 1370), 'Notte di San Rocco', font=font(120), fill='#F7F3E3'); save(im, 'Notte di San Rocco')

# 5 Cartoline: francobolli
im, d = new('#F7E3E8')
for i, c in enumerate(['#D1495B', '#EDAE49', '#00798C', '#30638E', '#EDAE49', '#D1495B', '#30638E', '#00798C', '#D1495B']):
    x, y = 130 + (i % 3) * 460, 130 + (i // 3) * 460
    d.rectangle((x, y, x + 420, y + 420), fill='#FFFFFF')
    d.rectangle((x + 34, y + 34, x + 386, y + 386), fill=c)
    if i % 2: d.polygon([(x + 34, y + 386), (x + 210, y + 130), (x + 386, y + 386)], fill='#F7E3E8')
    else: d.pieslice((x + 90, y + 90, x + 330, y + 330), 180, 360, fill='#F7E3E8')
save(im, 'Cartoline')

# 6 Terzo piano: finestre
im, d = new('#B5523B')
for r in range(5):
    for c in range(4):
        x, y = 170 + c * 330, 150 + r * 280; on = (r, c) in ((2, 1), (0, 3), (3, 2))
        d.rectangle((x, y, x + 210, y + 190), fill='#FFD166' if on else '#5E2A1E'); d.rectangle((x + 99, y, x + 111, y + 190), fill='#B5523B')
save(im, 'Terzo piano')

# 7 Officina: ingranaggi
im, d = new('#1B1B1E')
def gear(cx, cy, r, teeth, c, hole):
    pts = []
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4); rr = r if i % 4 in (0, 1) else r * 0.84
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    d.polygon(pts, fill=c); d.ellipse((cx - hole, cy - hole, cx + hole, cy + hole), fill='#1B1B1E')
gear(600, 660, 470, 16, '#FF7F11', 190); gear(1200, 1130, 320, 11, '#E2E8CE', 120); gear(1210, 420, 190, 8, '#ACBFA4', 70); save(im, 'Officina')

# 8 Il giardino dei venti: foglie
im, d = new('#DDE8C8')
for i in range(5):
    for j in range(5):
        x, y = i * 320, j * 320; c = ['#2D5A3D', '#4F8A4B', '#8DB255', '#C9D66B', '#1F3D2B'][(i * 2 + j * 3) % 5]
        if (i + j) % 2: d.pieslice((x, y, x + 640, y + 640), 180, 270, fill=c); d.pieslice((x - 320, y - 320, x + 320, y + 320), 0, 90, fill='#DDE8C8') if (i * j) % 3 == 0 else None
        else: d.pieslice((x - 320, y - 320, x + 320, y + 320), 0, 90, fill=c)
save(im, 'Il giardino dei venti')

# 9 Domenica sera: cerchi concentrici
im, d = new('#5B2A86')
for i, c in enumerate(['#7785AC', '#9AC6C5', '#A5E6BA', '#F5F1E3', '#360568', '#F2545B']): r = 760 - i * 125; d.ellipse((800 - r, 1050 - r, 800 + r, 1050 + r), fill=c)
save(im, 'Domenica sera')

# 10 Luce bassa: nebbia
im, d = new('#C9C6BD')
for k in range(26): y = 380 + k * 48; d.rectangle((0, y, N, y + 40 - k), fill='#A8A59B' if k % 2 else '#8E8B82')
d.ellipse((1010, 210, 1270, 470), fill='#F6C945'); d.text((110, 110), 'Luce bassa', font=font(150), fill='#3A3935'); save(im, 'Luce bassa')

# 11 Mille passi: scale
im, d = new('#F3E9DC')
for i in range(8): d.rectangle((i * 200, 1400 - i * 170, N, 1400 - i * 170 + 170), fill=['#5E3023', '#895737', '#C08552', '#DAB49D'][i % 4])
d.rectangle((0, 1570, N, N), fill='#5E3023'); save(im, 'Mille passi')

# 12 Moto ondoso: quadrati che ruotano
im, d = new('#0B4F6C')
for i in range(12):
    r, a = 1010 - i * 84, math.radians(i * 7.5)
    d.polygon([(800 + r * math.cos(a + k * math.pi / 2), 800 + r * math.sin(a + k * math.pi / 2)) for k in range(4)], fill=['#0B4F6C', '#01BAEF', '#FBFBFF', '#B80C09'][i % 4])
save(im, 'Moto ondoso')
